using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Explorer;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;

namespace KinSQL.Desktop.Shell;

/// <summary>Finds a table, a query or something to do by writing a part of its name.</summary>
internal sealed class Palette : UserControl
{
    private const int MostOfEach = 8;
    private static readonly Texts T = Texts.Current;

    /// <param name="Group">It is only in the first one of each group.</param>
    private sealed record Entry(IconKind Icon, string Name, string Detail, Action Run, Action? RunInOther = null, IReadOnlyList<string>? Keys = null)
    {
        public string Group { get; init; } = "";
        public string Written { get; init; } = "";
    }

    private readonly MainWindow _window;
    private readonly TextBox _box;
    private readonly ListBox _list = new ListBox { MaxHeight = 420, Name = "PaletteList" }.With("nav");
    private int _asked;

    public Palette(MainWindow window, string text)
    {
        _window = window;
        _box = new TextBox { Name = "PaletteBox", Text = text, PlaceholderText = T.PalettePlaceholder, Height = 50, FontSize = 14, InnerLeftContent = Ui.InnerIcon(IconKind.Search) }.With("plain").Named(T.SearchOrRun);
        _box.TextChanged += (_, _) => _ = FindAsync();
        _list.With("entries").Named(T.Results);
        _list.ItemTemplate = Ui.Template<Entry>(Show);
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        _list.AddHandler(PointerReleasedEvent, (_, e) => { if ((e.Source as Control)?.DataContext is Entry entry) Close(entry.Run); }, handledEventsToo: true);
        var top = new DockPanel { Children = { new Border { Child = Ui.Key("Esc"), Margin = new(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center }.Docked(Dock.Right), _box } };
        var help = Ui.Row(16, Hint("↑↓", T.PaletteMove), Hint("Ctrl ↵", T.PaletteOther), Hint(">", T.PaletteActions));
        help.Margin = new(14, 0);
        var foot = new Border { Height = 37, BorderThickness = new(0, 1, 0, 0), Child = help }.Paint(Border.BorderBrushProperty, "Line").Paint(Border.BackgroundProperty, "SurfaceSubtle");
        var card = new Border { Width = 600, Child = Ui.Column(0, top, Ui.Rule(), new Border { Padding = new(8), Child = _list }, foot), ClipToBounds = true }.With("card");
        card.CornerRadius = new(10);
        VerticalAlignment = VerticalAlignment.Top;
        HorizontalAlignment = HorizontalAlignment.Center;
        Margin = new(20, 105, 20, 20);
        Content = card;

        static Control Hint(string key, string text) => Ui.Row(6, Ui.Key(key), Ui.Line(text, "small muted"));
    }

    /// <summary>With what has to be done, or null.</summary>
    public event Action<Action?>? Closed;

    public void Start()
    {
        Dispatcher.UIThread.Post(() => { _box.Focus(); _box.CaretIndex = _box.Text?.Length ?? 0; }, DispatcherPriority.Loaded);
        _ = FindAsync();
    }

    public void Close(Action? run = null)
    {
        _asked++;
        Closed?.Invoke(run);
        Closed = null;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var last = _list.ItemCount - 1;
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Down: _list.SelectedIndex = _list.SelectedIndex >= last ? 0 : _list.SelectedIndex + 1; break;
            case Key.Up: _list.SelectedIndex = _list.SelectedIndex <= 0 ? last : _list.SelectedIndex - 1; break;
            case Key.Enter when _list.SelectedItem is Entry entry: Close(e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta ? entry.RunInOther ?? entry.Run : entry.Run); break;
            case Key.Enter or Key.Tab: break;
            default: return;
        }
        if (_list.SelectedItem is { } chosen) _list.ScrollIntoView(chosen);
        e.Handled = true;
    }

    private static Control Show(Entry entry)
    {
        var name = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var at = entry.Written.Length > 0 ? entry.Name.IndexOf(entry.Written, StringComparison.CurrentCultureIgnoreCase) : -1;
        if (at < 0) name.Text = entry.Name;
        else name.Inlines!.AddRange([new Run(entry.Name[..at]), new Run(entry.Name.Substring(at, entry.Written.Length)) { FontWeight = FontWeight.Bold }, new Run(entry.Name[(at + entry.Written.Length)..])]);
        var icon = Ui.Icon(entry.Icon, "ink2");
        icon.Margin = new(0, 0, 10, 0);
        Control right = entry.Keys is { Count: > 0 } keys ? Ui.Key(string.Join(' ', keys)) : Ui.Line(entry.Detail, "small muted");
        right.Margin = new(12, 0, 0, 0);
        var row = new Border { Height = 31, Child = new DockPanel { Children = { icon.Docked(Dock.Left), right.Docked(Dock.Right), name } } }.With("entry");
        AutomationProperties.SetName(row, $"{entry.Name} {entry.Detail}");
        if (entry.Group.Length == 0) return row;
        var group = Ui.Text(entry.Group, "small muted");
        group.Margin = new(9, 8, 0, 4);
        // It is not a part of what is chosen.
        group.IsHitTestVisible = false;
        return Ui.Column(0, group, row);
    }

    private async Task FindAsync()
    {
        var number = ++_asked;
        var written = (_box.Text ?? "").Trim();
        var onlyActions = written.StartsWith('>');
        if (onlyActions) written = written[1..].Trim();

        var objects = new List<Entry>();
        if (!onlyActions && written.Length > 0)
        {
            // The first letters go fast, and the server is asked only once.
            await Task.Delay(60);
            if (number != _asked) return;
            foreach (var connection in _window.Model.Connections.Where(connection => connection.Catalog != null).OrderByDescending(connection => connection == _window.Model.CurrentConnection).ToList())
            {
                try
                {
                    objects.AddRange(await ObjectsAsync(connection, written));
                }
                catch (Exception)
                {
                    // One that does not answer does not take away the others.
                }
                if (number != _asked) return;
            }
        }
        var model = _window.Model;
        var queries = onlyActions ? [] : model.Tabs.Where(tab => Has(tab.Title)).Select(tab => new Entry(tab.Icon, tab.Title, T.IsOpen, () => model.SelectedTab = tab))
            .Concat(model.SavedQueries.Where(query => Has(query.Name)).Select(query => new Entry(IconKind.Bookmark, query.Name, T.SavedOne, () => model.OpenSaved(query)))).Take(MostOfEach);
        var actions = _window.Actions.Where(action => action.Run != null && action.Id != "palette" && action.CanRun?.Invoke() != false && Has(action.Name))
            .Select(action => new Entry(IconKind.CornerDownLeft, action.Name, "", action.Run!, Keys: Shortcuts.Parts(action.Gesture))).Take(onlyActions ? 50 : MostOfEach);
        var entries = Group(T.Objects, Best(objects)).Concat(Group(T.QueriesGroup, queries)).Concat(Group(T.ActionsGroup, actions)).ToList();
        _list.ItemsSource = entries;
        _list.SelectedIndex = entries.Count > 0 ? 0 : -1;

        bool Has(string name) => name.Contains(written, StringComparison.CurrentCultureIgnoreCase);

        // What starts with it is what is usually looked for.
        IEnumerable<Entry> Best(IEnumerable<Entry> found) => found.OrderByDescending(entry => entry.Name.StartsWith(written, StringComparison.OrdinalIgnoreCase)).ThenBy(entry => entry.Name.Length).Take(MostOfEach);

        IEnumerable<Entry> Group(string group, IEnumerable<Entry> found) => found.Select((entry, i) => entry with { Group = i == 0 ? group : "", Written = written });
    }

    private async Task<List<Entry>> ObjectsAsync(Connection connection, string written)
    {
        var found = new List<Entry>();
        var catalog = connection.Catalog!;
        // The other schemas are looked at only if they have already been read or are few.
        var schemas = await catalog.SchemasAsync();
        var usual = _window.Model.SelectedTab is { } tab && tab.Connection == connection && tab.Schema.Length > 0 ? tab.Schema : catalog.DefaultSchema;
        foreach (var schema in schemas.Count <= 12 ? schemas : usual.Length > 0 ? [usual] : [])
        {
            foreach (var o in (await catalog.ObjectsAsync(schema)).Where(o => o.Name.Contains(written, StringComparison.OrdinalIgnoreCase)).Take(200))
            {
                found.Add(new(o.Kind == ObjectKind.View ? IconKind.Eye : IconKind.PanelsTopLeft, o.Name, $"{(o.Kind == ObjectKind.View ? T.ViewWord : T.TableWord)} · {o.Schema}",
                    () => _ = _window.Model.OpenTableAsync(connection, o)));
            }
        }
        return found;
    }
}
