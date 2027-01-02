using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Tables;

namespace KinSQL.Desktop.Stored;

/// <summary>The definition of a routine, a trigger, a sequence or an event, and what the server says of it. Nothing of it runs from here.</summary>
internal sealed class StoredPage : UserControl
{
    private static readonly Texts T = Texts.Current;

    private readonly StoredTab _tab;
    private readonly MainWindow _window;
    private readonly SqlDocument _document;
    private readonly DockPanel _whole;
    private readonly Control _editor;
    private readonly Control _hidden;
    private readonly Button _copy, _open;
    private readonly StackPanel _side = Ui.Column(0);
    private readonly TextBlock _status = Ui.Line(""), _lines = Ui.Line("", "mono small");
    private readonly ContentControl _content = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };

    public StoredPage(StoredTab tab, MainWindow window)
    {
        (_tab, _window) = (tab, window);
        var connection = tab.Connection!;
        _document = new(connection.Provider.Dialect);
        var editor = new SqlEditor { Sql = _document, IsReadOnly = true, Name = "StoredEditor" }.Named(T.Definition);
        editor.Apply(window.Model.Settings);
        _editor = editor;
        // It is not the same as an empty definition, and it says what can be done.
        _hidden = Ui.Empty(T.DefinitionHidden, T.DefinitionHiddenText);
        _hidden.Name = "HiddenDefinition";
        (_status.Name, _lines.Name) = ("StoredStatus", "StoredLines");
        _copy = Ui.Button(T.Copy, () => _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(_document.Text.Text), IconKind.Copy, name: "CopyStoredButton");
        _open = Ui.Button(T.OpenInEditor, () => window.Model.Open(connection, tab.Item.Schema, _document.Text.Text, tab.Item.Name), IconKind.CodeXml, name: "OpenStoredButton");
        var refresh = Ui.Button(T.Refresh, ReadAgain, IconKind.RefreshCw, "sq", "RefreshStoredButton");
        _whole = new()
        {
            Children =
            {
                new Border { Child = Ui.Spread(Ui.Line(T.Definition, "section"), _copy, _open, refresh) }.With("bar").Docked(Dock.Top),
                new Border { Child = Ui.Spread(_status, _lines) }.With("foot").Docked(Dock.Bottom),
                new Border { Child = Ui.Scroll(_side) }.With("aside").Docked(Dock.Right),
                new Panel { Children = { _editor, _hidden } },
            },
        };
        Content = new DockPanel { Children = { new TableHead(tab, window, T.Name(FoundOf(tab.Item.Kind))).Docked(Dock.Top), _content } };
        tab.PropertyChanged += OnTabChanged;
        Show();
    }

    public void ReadAgain() => _ = _tab.LoadAsync();

    public static FoundKind FoundOf(StoredKind kind) => FoundKind.Function + (int)kind;

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StoredTab.Details) or nameof(StoredTab.IsLoading) or nameof(StoredTab.IsMissing) or nameof(StoredTab.Problem)) Show();
    }

    private void Show()
    {
        if (_tab.Details is { } details) Show(details);
        else if (_tab.Problem.Length > 0) _content.Content = Ui.Empty(T.CouldNotRead(_tab.Title), _tab.Problem, Ui.Button(T.TryAgain, ReadAgain, classes: "primary", name: "TryAgainButton"));
        else if (_tab is { IsMissing: true, IsLoading: false })
            _content.Content = Ui.Empty(T.StoredMissing(_tab.Title), _tab.Connection is { Provider.IsFile: false } ? T.StoredMissingText : "", Ui.Button(T.TryAgain, ReadAgain, name: "TryAgainButton"));
        else _content.Content = Ui.Empty(T.Loading, "", Ui.Button(T.Stop, _tab.StopReading, IconKind.CircleStop, name: "StopReadingButton"));
    }

    private void Show(StoredDetails details)
    {
        var text = details.Sql is { } sql ? sql.TrimEnd().TrimEnd(';') + ";" : "";
        // The place where it is being read stays.
        if (_document.Text.Text != text) _document.Text.Text = text;
        (_editor.IsVisible, _hidden.IsVisible) = (details.Sql != null, details.Sql == null);
        _copy.IsEnabled = _open.IsEnabled = details.Sql != null;
        _status.Text = _tab.IsLoading ? T.Loading : details.Sql == null ? T.DefinitionHidden : T.OnlyToRead;
        _lines.Text = details.Sql == null ? "" : T.LineCount(_document.Text.LineCount);

        _side.Children.Clear();
        if (details.Table is { } table)
        {
            var open = Link($"{table.Schema}.{table.Name}", table.Kind == ObjectKind.View ? IconKind.Eye : IconKind.PanelsTopLeft, () => _ = _window.Model.OpenTableAsync(_tab.Connection!, table));
            _side.Children.Add(Ui.Section(Ui.Text(table.Kind == ObjectKind.View ? T.ViewWord : T.TableWord, "bold"), open));
        }
        if (details.Calls is { } called)
            _side.Children.Add(Ui.Section(Ui.Text(T.CallsFunction, "bold"), Link($"{called.Schema}.{called.Label}", StoredTab.IconOf(called.Kind), () => _ = _window.Model.OpenStoredAsync(_tab.Connection!, called))));
        if (details.Facts.Count > 0) _side.Children.Add(Ui.Section([.. details.Facts.Select(Fact)]));
        _content.Content = _whole;

        static Control Link(string name, IconKind icon, Action run)
        {
            var link = Ui.Button(name, run, icon, "ghost mono");
            (link.HorizontalAlignment, link.Margin) = (HorizontalAlignment.Left, new(-12, -4));
            ToolTip.SetTip(link, name);
            return link;
        }
    }

    /// <summary>Each value is whole: the arguments of a function can be long.</summary>
    private static Control Fact(StoredFact fact)
    {
        var value = new SelectableTextBlock { Text = fact.Value switch { null => T.NoPermissionToSee, "" => T.NoneYet, var text => text }, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        value.With(string.IsNullOrEmpty(fact.Value) ? "muted" : fact.Kind == StoredFactKind.Comment ? "" : "mono");
        return Ui.Column(1, Ui.Text(T.Name(fact.Kind), "small ink2"), value.Named($"{T.Name(fact.Kind)}: {value.Text}"));
    }
}
