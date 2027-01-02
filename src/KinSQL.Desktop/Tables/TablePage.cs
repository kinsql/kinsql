using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Tables;

/// <summary>A part where something can be looked for by its name.</summary>
internal interface IFindingPart
{
    /// <summary>Goes to it with the keyboard, or says that it is not there.</summary>
    bool GoTo(WantedItem wanted);
}

/// <summary>A table or a view. Each part is made the first time that it is seen.</summary>
internal sealed class TablePage : UserControl, IPage
{
    private static readonly Texts T = Texts.Current;

    private readonly TableTab _tab;
    private readonly MainWindow _window;
    private readonly TablePart[] _parts;
    private readonly Dictionary<TablePart, Control> _made = [];
    private readonly ContentControl _content = new() { HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch };
    private readonly ListBox _chooser;
    private bool _couldWrite;

    public TablePage(TableTab tab, MainWindow window)
    {
        (_tab, _window) = (tab, window);
        var hasUsers = tab.Connection is { Provider.IsFile: false };
        _parts = !tab.IsView ? [TablePart.Data, TablePart.Structure, TablePart.Indexes, TablePart.Definition]
            : hasUsers ? [TablePart.Data, TablePart.Definition, TablePart.Permissions] : [TablePart.Data, TablePart.Definition];
        var parts = Ui.Segmented(T.PartsOf(tab.Title), [.. _parts.Select(part => T.Name(part, tab.IsView))], Math.Max(0, Array.IndexOf(_parts, tab.Part)), chosen => tab.Part = _parts[chosen]);
        _chooser = (ListBox)parts.Child!;
        _chooser.Name = "TableParts";
        var head = new TableHead(tab, window, tab.IsView ? T.ViewWord : "");
        head.Actions.Children.Add(parts);
        if (tab.IsFollowed) head.Actions.Children.Insert(0, BackButton(tab, window));
        Content = new DockPanel { Children = { head.Docked(Dock.Top), _content } };
        tab.PropertyChanged += OnTabChanged;
        if (tab.Connection is { } connection)
        {
            _couldWrite = connection.CanWrite;
            tab.Follow(connection, FollowConnection);
        }
        Show();
    }

    /// <summary>Goes to the row where the key was followed.</summary>
    private static Button BackButton(TableTab tab, MainWindow window)
    {
        var button = Ui.Button(T.GoToLastTab, window.Model.GoBack, IconKind.ChevronLeft, "ghost", "BackToRowButton");
        tab.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TableTab.Origin)) Show(); };
        Show();
        return button;

        void Show()
        {
            button.IsVisible = tab.Origin != null;
            if (tab.Origin is not { } origin) return;
            var text = T.BackTo(origin.Tab.Title);
            var words = Ui.Line(text);
            words.MaxWidth = 220;
            button.Content = Ui.Row(8, Ui.Icon(IconKind.ChevronLeft), words);
            button.Named(text);
            ToolTip.SetTip(button, text);
        }
    }

    /// <summary>The part that is seen.</summary>
    internal Control? Current => _content.Content as Control;

    public void Shown() => Show();

    private void FollowConnection()
    {
        if (_tab.Connection is not { } connection || connection.CanWrite == _couldWrite) return;
        _couldWrite = connection.CanWrite;
        // Only a result that was read to be changed can be changed.
        _tab.ReadRowsLater();
        if (_window.Model.SelectedTab == _tab) Show();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TableTab.Part) or nameof(TableTab.Details) or nameof(TableTab.IsLoading) or nameof(TableTab.Problem)) Show();
        if (e.PropertyName is nameof(TableTab.Wanted) or nameof(TableTab.IsLoading)) GoToWantedLater();
    }

    private void Show()
    {
        _chooser.SelectedIndex = Math.Max(0, Array.IndexOf(_parts, _tab.Part));
        if (_tab.Details == null)
        {
            if (_tab.Problem.Length > 0) _content.Content = Ui.Empty(T.CouldNotRead(_tab.Title), _tab.Problem, Ui.Button(T.TryAgain, () => _ = _tab.LoadAsync(again: true), classes: "primary", name: "TryAgainButton"));
            else
            {
                _content.Content = Ui.Empty(T.Loading);
                _ = _tab.LoadAsync();
            }
            return;
        }
        if (!_made.TryGetValue(_tab.Part, out var part)) _made[_tab.Part] = part = Create(_tab.Part);
        _content.Content = part;
        if (_tab.Part == TablePart.Data || (_tab.Part == TablePart.Definition && _tab.IsView)) _ = _tab.ShowRowsAsync();
        (part as IPage)?.Shown();
    }

    // The list has no rows until it is drawn. By then the user can be looking at something else.
    private void GoToWantedLater() => Dispatcher.UIThread.Post(() =>
    {
        if (_tab is not { Wanted: { } wanted, IsLoading: false, Details: not null }) return;
        var isSeen = _window.Model.SelectedTab == _tab && !_window.Overlay.IsVisible;
        // It could be new, and what is shown is from before. What the user has not saved is not thrown away to look for it.
        if (isSeen && Current is IFindingPart part && !part.GoTo(wanted) && !wanted.WasRead && _tab is { IsDirty: false, IsWorking: false })
        {
            _tab.Wanted = wanted with { WasRead = true };
            _ = _tab.LoadAsync(again: true);
        }
        else _tab.Wanted = null;
    }, DispatcherPriority.Background);

    private Control Create(TablePart part) => part switch
    {
        TablePart.Data => new DataPart(_tab, _window),
        TablePart.Structure => new StructurePart(_tab, _window),
        TablePart.Indexes => new IndexesPart(_tab, _window),
        TablePart.Definition when _tab.IsView => new ViewPart(_tab, _window),
        TablePart.Definition => new DefinitionPart(_tab, _window),
        _ => new PermissionsPart(_tab),
    };

    /// <summary>What the key to save does here.</summary>
    public void Save()
    {
        if (Current is DataPart data) data.Save();
        else if (Current is ViewPart view) view.Save();
        else if (Current is StructurePart) _ = _tab.SaveDraftAsync();
    }

    public void ReadAgain() => _ = Current is DataPart ? _tab.ReadRowsAsync(_tab.Offset) : _tab.LoadAsync(again: true);
}

/// <summary>The name of what is shown, where it is and whether it can be changed.</summary>
internal sealed class TableHead : UserControl
{
    private static readonly Texts T = Texts.Current;

    public TableHead(StructureTab tab, MainWindow window, string kind = "")
    {
        var connection = tab.Connection!;
        var title = Ui.Line(tab.Title, "doc");
        title[!TextBlock.TextProperty] = Avalonia.Data.CompiledBinding.Create((DocumentTab shown) => shown.Title, tab);
        var crumb = Ui.Line("", "crumb");
        Actions = Ui.Row(8, new ModeButton(tab, window));
        Content = new Border { Child = Ui.Spread(Ui.Column(0, title, crumb), Actions) }.With("head");
        tab.Follow(connection, Show);
        tab.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StructureTab.Schema)) Show(); };
        Show();

        void Show()
        {
            var where = connection.Provider.IsFile ? connection.Name : string.Join("  /  ", new[] { connection.Name, tab.Schema }.Where(part => part.Length > 0));
            crumb.Text = kind.Length > 0 ? $"{where}  /  {kind}" : where;
        }
    }

    public StackPanel Actions { get; }
}

/// <summary>Says if the connection writes and what kind of database it is, and changes the first.</summary>
internal sealed class ModeButton : StackPanel
{
    private static readonly Texts T = Texts.Current;

    protected override Type StyleKeyOverride => typeof(StackPanel);

    public ModeButton(StructureTab tab, MainWindow window)
    {
        var connection = tab.Connection!;
        (Orientation, Spacing) = (Avalonia.Layout.Orientation.Horizontal, 8);
        var mode = Ui.Button(T.ReadOnly, () => _ = window.Model.AllowWritingAsync(connection, !connection.CanWrite), classes: "ghost", name: "TableModeButton");
        var environment = new Panel();
        Children.AddRange([environment, mode]);
        tab.Follow(connection, Show);
        tab.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StructureTab.IsWorking)) Show(); };
        Show();

        void Show()
        {
            var canWrite = connection.CanWrite;
            mode.Content = Ui.Row(8, Ui.Icon(canWrite ? IconKind.TriangleAlert : IconKind.Lock, canWrite ? "warn" : "ink2"), Ui.Line(canWrite ? T.Writing : T.ReadOnly, canWrite ? "bold warn" : "ink2"));
            mode.Classes.Set("on", canWrite);
            mode.Named(canWrite ? T.Writing : T.ReadOnly);
            mode.IsEnabled = !tab.IsWorking;
            ToolTip.SetTip(mode, canWrite ? T.StopWriting : T.AllowWriting);
            environment.Children.Clear();
            if (connection.Profile.Environment is not DatabaseEnvironment.Development and var name) environment.Children.Add(Ui.Badge(T.Name(name), name == DatabaseEnvironment.Production ? "warn" : "info"));
        }
    }
}

/// <summary>What a part says at the bottom, and how the last change went.</summary>
internal sealed class ChangeFoot : Border
{
    private static readonly Texts T = Texts.Current;

    protected override Type StyleKeyOverride => typeof(Border);

    private readonly StructureTab _tab;
    private readonly Panel _left = new();
    private readonly Control _usual;
    private readonly Icon _icon = new() { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, Margin = new(0, 2, 8, 0) };
    private readonly SelectableTextBlock _message = new() { Name = "ChangeMessage", TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxHeight = 110 };
    private readonly Button _stop;

    public ChangeFoot(StructureTab tab, Control usual, params ReadOnlySpan<Control> right)
    {
        _tab = tab;
        this.With("foot");
        _usual = usual;
        usual.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        _stop = Ui.Button(T.Stop, tab.Stop, IconKind.CircleStop, "quiet", "StopChangeButton");
        _left.Children.AddRange([usual, new DockPanel { Children = { _icon.Docked(Dock.Left), _message } }]);
        Child = Ui.Spread(_left, [_stop, .. right]);
        tab.PropertyChanged += (_, _) => Show();
        Show();
    }

    private void Show()
    {
        var hasMessage = _tab.Message.Length > 0;
        _usual.IsVisible = !hasMessage;
        _left.Children[1].IsVisible = hasMessage;
        _message.Text = _tab.Message;
        (_icon.Kind, _icon.IsVisible) = (_tab.HasProblem ? IconKind.CircleAlert : IconKind.CircleCheck, !_tab.IsWorking);
        foreach (var (name, isOn) in new[] { ("bad", _tab.HasProblem), ("ok", !_tab.HasProblem && !_tab.IsWorking) })
        {
            _icon.Classes.Set(name, isOn);
            _message.Classes.Set(name, isOn);
        }
        _stop.IsVisible = _tab.IsWorking;
    }
}
