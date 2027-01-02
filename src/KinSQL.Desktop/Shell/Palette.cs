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
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Explorer;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Stored;

namespace KinSQL.Desktop.Shell;

/// <summary>
/// Finds a table, a query, a snippet or something to do by writing a part of its name. After an @, the server looks for it among everything
/// that the connection has, also the columns, the keys, the indexes, the routines and the triggers.
/// </summary>
internal sealed class Palette : UserControl
{
    public const string ObjectsMark = "@";
    private const int MostOfEach = 8;
    private const double WidestDetail = 340;
    // The first letters go fast, and the server is asked only once.
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(60);
    private static readonly Texts T = Texts.Current;

    /// <param name="Group">It is only in the first one of each group.</param>
    private sealed record Entry(IconKind Icon, string Name, string Detail, Action Run, Action? RunInOther = null, IReadOnlyList<string>? Keys = null)
    {
        public string Group { get; init; } = "";
        public string Written { get; init; } = "";

        /// <summary>It changes what is shown here, and does not close it.</summary>
        public bool Stays { get; init; }
    }

    private readonly MainWindow _window;
    private readonly TextBox _box;
    private readonly ListBox _list = new ListBox { MaxHeight = 420, Name = "PaletteList" }.With("nav");
    private readonly TextBlock _note = Ui.Text("", "small muted");
    private int _asked;

    // What the server found for the text that is written.
    private List<FoundObject> _found = [];
    private CancellationTokenSource? _searching;
    private CancellationTokenSource? _preparing;
    private bool _isOld, _opensFirst;

    public Palette(MainWindow window, string text)
    {
        _window = window;
        _box = new TextBox { Name = "PaletteBox", Text = text, PlaceholderText = T.PalettePlaceholder, Height = 50, FontSize = 14, InnerLeftContent = Ui.InnerIcon(IconKind.Search) }.With("plain").Named(T.SearchOrRun);
        _box.TextChanged += (_, _) => _ = FindAsync();
        _list.With("entries").Named(T.Results);
        _list.ItemTemplate = Ui.Template<Entry>(Show);
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        _list.AddHandler(PointerReleasedEvent, (_, e) => { if ((e.Source as Control)?.DataContext is Entry entry) Choose(entry); }, handledEventsToo: true);
        (_note.Name, _note.Margin) = ("PaletteNote", new(17, 0, 17, 10));
        // It changes while the keyboard is in the box, so a screen reader has to say it.
        AutomationProperties.SetLiveSetting(_note, AutomationLiveSetting.Polite);
        Say("");
        var top = new DockPanel { Children = { new Border { Child = Ui.Key("Esc"), Margin = new(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center }.Docked(Dock.Right), _box } };
        var help = Ui.Row(16, Hint("↑↓", T.PaletteMove), Hint("Ctrl ↵", T.PaletteOther), Hint(ObjectsMark, T.PaletteObjects), Hint(">", T.PaletteActions));
        help.Margin = new(14, 0);
        var foot = new Border { Height = 37, BorderThickness = new(0, 1, 0, 0), Child = help }.Paint(Border.BorderBrushProperty, "Line").Paint(Border.BackgroundProperty, "SurfaceSubtle");
        var card = new Border { Width = 600, Child = Ui.Column(0, top, Ui.Rule(), new Border { Padding = new(8), Child = _list }, _note, foot), ClipToBounds = true }.With("card");
        card.CornerRadius = new(10);
        VerticalAlignment = VerticalAlignment.Top;
        HorizontalAlignment = HorizontalAlignment.Center;
        Margin = new(20, 105, 20, 20);
        Content = card;

        static Control Hint(string key, string text) => Ui.Row(6, Ui.Key(key), Ui.Line(text, "small muted"));
    }

    /// <summary>With what has to be done, or null.</summary>
    public event Action<Action?>? Closed;

    /// <summary>Asks for the objects after some that are already here. The tests answer in the order that they want.</summary>
    internal Func<Catalog, string, int, CancellationToken, Task<FoundPage>> Find { get; set; } = (catalog, text, offset, cancel) => catalog.SearchAsync(text, offset, cancel);

    public void Start()
    {
        Dispatcher.UIThread.Post(() => { _box.Focus(); _box.CaretIndex = _box.Text?.Length ?? 0; }, DispatcherPriority.Loaded);
        _ = FindAsync();
    }

    public void Close(Action? run = null)
    {
        Forget();
        _preparing?.Cancel();
        Closed?.Invoke(run);
        Closed = null;
    }

    /// <summary>What was asked before is not wanted any more, and the server is told to stop.</summary>
    private int Forget()
    {
        _searching?.Cancel();
        (_searching, _isOld, _opensFirst) = (null, false, false);
        return ++_asked;
    }

    private void Choose(Entry entry, bool inOther = false)
    {
        if (entry.Stays) entry.Run();
        else Close(inOther ? entry.RunInOther ?? entry.Run : entry.Run);
    }

    private void Say(string text, bool isProblem = false)
    {
        (_note.Text, _note.IsVisible) = (text, text.Length > 0);
        _note.Classes.Set("bad", isProblem);
        _note.Classes.Set("muted", !isProblem);
    }

    private void Show(IReadOnlyList<Entry> entries, int selected = 0)
    {
        _list.ItemsSource = entries;
        _list.IsVisible = entries.Count > 0;
        _list.SelectedIndex = Math.Min(selected, entries.Count - 1);
        if (_list.SelectedItem is { } chosen) _list.ScrollIntoView(chosen);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var last = _list.ItemCount - 1;
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            // What is shown is of the text before, until the server answers. Nothing of it is opened by mistake.
            case Key.Down or Key.Up when _isOld: break;
            case Key.Enter when _isOld: _opensFirst = true; break;
            case Key.Down: _list.SelectedIndex = _list.SelectedIndex >= last ? 0 : _list.SelectedIndex + 1; break;
            case Key.Up: _list.SelectedIndex = _list.SelectedIndex <= 0 ? last : _list.SelectedIndex - 1; break;
            case Key.Enter when _list.SelectedItem is Entry entry: Choose(entry, e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta); break;
            case Key.Enter or Key.Tab: break;
            default: return;
        }
        if (_list.SelectedItem is { } chosen) _list.ScrollIntoView(chosen);
        e.Handled = true;
    }

    private static Control Show(Entry entry)
    {
        var name = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var at = entry.Written.Length > 0 ? entry.Name.IndexOf(entry.Written, StringComparison.OrdinalIgnoreCase) : -1;
        if (at < 0) name.Text = entry.Name;
        else name.Inlines!.AddRange([new Run(entry.Name[..at]), new Run(entry.Name.Substring(at, entry.Written.Length)) { FontWeight = FontWeight.Bold }, new Run(entry.Name[(at + entry.Written.Length)..])]);
        var icon = Ui.Icon(entry.Icon, "ink2");
        icon.Margin = new(0, 0, 10, 0);
        Control right = entry.Keys is { Count: > 0 } keys ? Ui.Key(string.Join(' ', keys)) : Ui.Line(entry.Detail, "small muted");
        right.Margin = new(12, 0, 0, 0);
        right.MaxWidth = WidestDetail;
        var row = new Border { Height = 31, Child = new DockPanel { Children = { icon.Docked(Dock.Left), right.Docked(Dock.Right), name } } }.With("entry");
        AutomationProperties.SetName(row, $"{entry.Name} {entry.Detail}");
        // Two objects with the same name can be different only in what was cut.
        if (entry.Detail.Length > 0) ToolTip.SetTip(row, $"{entry.Name}\n{entry.Detail}");
        if (entry.Group.Length == 0) return row;
        var group = Ui.Text(entry.Group, "small muted");
        group.Margin = new(9, 8, 0, 4);
        // It is not a part of what is chosen.
        group.IsHitTestVisible = false;
        return Ui.Column(0, group, row);
    }

    private async Task FindAsync()
    {
        var number = Forget();
        var written = (_box.Text ?? "").Trim();
        if (written.StartsWith(ObjectsMark, StringComparison.Ordinal))
        {
            _found = [];
            await FindObjectsAsync(number, written[ObjectsMark.Length..].Trim());
            return;
        }
        Say("");
        var onlyActions = written.StartsWith('>');
        if (onlyActions) written = written[1..].Trim();

        var objects = new List<Entry>();
        if (!onlyActions && written.Length > 0)
        {
            await Task.Delay(Pause);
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
        // Without a text there are none, because all of them would hide what is usual.
        var snippets = onlyActions || written.Length == 0 ? [] : model.SnippetsFor(model.CurrentConnection?.Provider).Where(snippet => Has(snippet.Name))
            .Select(snippet => new Entry(IconKind.SquarePen, snippet.Name, SnippetText.OneLine(snippet.Text, 80), () => _window.InsertSnippet(snippet))).Take(MostOfEach);
        var actions = _window.Actions.Where(action => action.Run != null && action.Id != "palette" && action.CanRun?.Invoke() != false && Has(action.Name))
            .Select(action => new Entry(IconKind.CornerDownLeft, action.Name, "", action.Run!, Keys: Shortcuts.Parts(action.Gesture))).Take(onlyActions ? 50 : MostOfEach);
        var entries = Group(T.Objects, Best(objects)).Concat(Group(T.QueriesGroup, queries)).Concat(Group(T.Snippets, snippets)).Concat(Group(T.ActionsGroup, actions)).ToList();
        Show(entries);

        bool Has(string name) => name.Contains(written, StringComparison.CurrentCultureIgnoreCase);

        // What starts with it is what is usually looked for.
        IEnumerable<Entry> Best(IEnumerable<Entry> found) => found.OrderByDescending(entry => entry.Name.StartsWith(written, StringComparison.OrdinalIgnoreCase)).ThenBy(entry => entry.Name.Length).Take(MostOfEach);

        IEnumerable<Entry> Group(string group, IEnumerable<Entry> found) => found.Select((entry, i) => entry with { Group = i == 0 ? group : "", Written = written });
    }

    /// <summary>Asks the server for the first objects with a name, or for the ones after <see cref="_found"/>.</summary>
    private async Task FindObjectsAsync(int number, string written)
    {
        var model = _window.Model;
        var connection = model.CurrentConnection;
        if (connection?.Catalog is not { } catalog)
        {
            Show(connection == null ? [] : [new(IconKind.Link, T.ConnectTo(connection.Name), "", () => _ = ConnectAsync(connection, written))]);
            Say(connection == null ? T.NoConnectionsShort : T.NotConnectedYet);
            return;
        }
        // A new letter stops the search, and not this.
        if (_preparing == null) _ = catalog.PrepareSearchAsync((_preparing = new()).Token);
        if (written.Length == 0)
        {
            Show([]);
            Say(T.WriteAName);
            return;
        }
        using var search = _searching = new CancellationTokenSource();
        var before = _found.Count;
        _isOld = before == 0;
        FoundPage page;
        try
        {
            if (before == 0) await Task.Delay(Pause, search.Token);
            Say(T.Searching);
            page = await Find(catalog, written, before, search.Token);
        }
        catch (Exception error)
        {
            if (number != _asked) return;
            (_searching, _isOld) = (null, false);
            if (before == 0) Show([]);
            Say(Errors.Describe(error), true);
            return;
        }
        // An answer that arrives late is of another text.
        if (number != _asked) return;
        (_searching, _isOld) = (null, false);
        _found.AddRange(page.Items);
        if (_found.Count == 0)
        {
            Show([]);
            Say(T.NoObjectFound(connection.Name, !connection.Provider.IsFile));
            return;
        }
        var entries = _found.Select((found, i) => new Entry(IconOf(found.Kind), found.Stored?.Label ?? found.Name, DetailOf(found), () => _ = model.OpenFoundAsync(connection, found)) { Group = i == 0 ? T.ObjectsOf(connection.Name) : "", Written = written }).ToList();
        if (_opensFirst && before == 0)
        {
            Close(entries[0].Run);
            return;
        }
        if (page.HasMore) entries.Add(new(IconKind.ChevronDown, T.ShowMore, "", () => _ = FindObjectsAsync(Forget(), written)) { Stays = true });
        Show(entries, before);
        Say(T.FoundCount(_found.Count, page.HasMore));
    }

    private async Task ConnectAsync(Connection connection, string written)
    {
        var model = _window.Model;
        if (model.Explorer.Rows.FirstOrDefault(row => row.IsConnection && row.Connection == connection) is { } row) await model.Explorer.ExpandAsync(row);
        // Why it could not is already said there.
        if (connection.IsConnected && model.CurrentConnection == connection) _window.FindObject(written);
    }

    private static string DetailOf(FoundObject found) => found.Kind is FoundKind.Table or FoundKind.View || found.Stored is { Table.Length: 0 }
        ? $"{T.Name(found.Kind)} · {found.Owner.Schema}"
        : T.FoundIn(T.Name(found.Kind), found.Owner.Name, found.Owner.Schema);

    private static IconKind IconOf(FoundKind kind) => kind switch
    {
        FoundKind.Table => IconKind.PanelsTopLeft,
        FoundKind.View => IconKind.Eye,
        FoundKind.Column => IconKind.Columns3,
        FoundKind.ForeignKey => IconKind.Link,
        FoundKind.Index => IconKind.ListTree,
        >= FoundKind.Function => StoredTab.IconOf(StoredKind.Function + (kind - FoundKind.Function)),
        _ => IconKind.Key,
    };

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
                var table = new FoundObject(o, o.Kind == ObjectKind.View ? FoundKind.View : FoundKind.Table, o.Name);
                found.Add(new(IconOf(table.Kind), o.Name, DetailOf(table), () => _ = _window.Model.OpenFoundAsync(connection, table)));
            }
        }
        return found;
    }
}
