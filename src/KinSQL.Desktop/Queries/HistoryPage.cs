using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using KinSQL.Core.Queries;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Queries;

/// <summary>What ran before, the queries that were saved with a name, and the snippets.</summary>
internal sealed class HistoryPage : UserControl, IPage
{
    private static readonly Texts T = Texts.Current;

    private readonly MainWindow _window;
    private readonly TextBox _search = Ui.Search(T.SearchSql, 260);
    private readonly ComboBox _connection;
    private readonly ComboBox _state;
    private readonly TextBlock _count = Ui.Line("", "muted");
    private readonly DataList<HistoryEntry> _ran;
    private readonly DataList<SavedQuery> _saved;
    private readonly DataList<Snippet> _snippets;
    private readonly Panel _noSnippets;
    private readonly ListBox _parts;
    private readonly Button _clear;
    private readonly Button _new;
    private readonly PageTab _tab;
    private int _part;
    private readonly Border _aside = new Border { Width = 318 }.With("aside");
    private readonly DispatcherTimer _wait;
    private int _asked;

    public HistoryPage(PageTab tab, MainWindow window)
    {
        (_tab, _window) = (tab, window);
        var model = window.Model;
        var connections = new[] { T.AllConnections }.Concat(model.Connections.Select(connection => connection.Name)).ToList();
        _connection = Ui.Choice(connections, 0, _ => Find()).Named(T.Connection);
        _state = Ui.Choice([T.AllStates, T.StateDone, T.StateFailed, T.StateCanceled], 0, _ => Find()).Named(T.State);
        (_connection.Width, _state.Width) = (160, 160);
        _wait = new(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => { _wait!.Stop(); Find(); });
        _wait.Stop();
        _search.TextChanged += (_, _) => { _wait.Stop(); _wait.Start(); };

        _ran = new(T.History,
        [
            new(T.Hour, "124", entry => Ui.Line(T.Moment(entry.Started), "mono ink2")),
            new(T.Query, "*", entry => Ui.Line(OneLine(entry.Text), "mono")),
            new(T.State, "120", entry => StateOf(entry.Outcome)),
            new(T.Lasted, "90", entry => Ui.Line(T.Duration(entry.Elapsed), "mono"), true),
            new(T.RowsWord, "90", entry => Ui.Line(T.Count(entry.Rows), "mono"), true),
        ], "mid")
        { Opened = model.OpenHistory, Chosen = ShowEntry };
        _saved = new(T.Saved, [
            new(T.ConnectionName, "220", query => Ui.Line(query.Name, "bold")),
            new(T.Connection, "160", query => Ui.Line(model.Connections.FirstOrDefault(c => c.Profile.Id == query.ConnectionId)?.Name ?? "", "ink2")),
            new(T.Query, "*", query => Ui.Line(OneLine(query.Text), "mono"))], "mid")
        { Opened = model.OpenSaved, Chosen = ShowSaved, IsVisible = false };
        _snippets = new(T.Snippets, [
            new(T.ConnectionName, "220", snippet => Ui.Line(snippet.Name, "bold")),
            new(T.SnippetEngine, "160", snippet => Ui.Line(EngineOf(snippet), "ink2")),
            new("SQL", "*", snippet => Ui.Line(OneLine(snippet.Text), "mono"))], "mid")
        { Opened = snippet => _ = model.EditSnippetAsync(snippet), Chosen = ShowSnippet };
        _noSnippets = new Panel { Children = { Ui.Empty(T.NoSnippets, T.NoSnippetsText, Ui.Button(T.NewSnippet, () => _ = model.NewSnippetAsync(), IconKind.Plus, "primary")) } };
        _parts = Ui.Tabs(T.History, Names(), PartOf(tab.Part), ShowPart);
        _clear = Ui.Button(T.ClearHistory, () => _ = ClearAsync(), IconKind.Trash2);
        _new = Ui.Button(T.NewSnippet, () => _ = model.NewSnippetAsync(), IconKind.Plus, name: "NewSnippetButton");
        tab.Part = "";

        var bar = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new(0, 8) };
        bar.Children.AddRange([_search, _connection, _state]);
        var head = new Border { Child = Ui.Spread(Ui.Column(0, Ui.Line(T.HistoryTitle, "page"), Ui.Line(T.OnlyHere, "crumb")), _clear, _new) }.With("head big");
        Foot = new Border
        {
            Child = Ui.Spread(Ui.Line(model.Settings.HistoryDays > 0 ? T.HistoryNote(model.Settings.HistoryDays) : T.NoHistoryKept, "ink2"),
                Ui.Button(T.ChangeInPrivacy, () => model.OpenPage(PageKind.Preferences, part: "privacy"), classes: "link")),
        }.With("foot");
        Content = new DockPanel
        {
            Children =
            {
                head.Docked(Dock.Top),
                new Border { Child = _parts, Padding = new(10, 0), BorderThickness = new(0, 0, 0, 1) }.Paint(Border.BorderBrushProperty, "Line").Docked(Dock.Top),
                (Bar = new Border { Child = Ui.Spread(bar, _count) }.With("bar")).Docked(Dock.Top),
                Foot.Docked(Dock.Bottom),
                _aside.Docked(Dock.Right),
                new Panel { Children = { _ran, _saved, _snippets, _noSnippets } },
            },
        };
        tab.FollowList(model.SavedQueries, ShowSavedList);
        tab.FollowList(model.Snippets, ShowSnippetList);
        ShowPart(_parts.SelectedIndex);
    }

    private Border Bar { get; }
    private Border Foot { get; }

    /// <summary>Something else may have run since it was seen.</summary>
    public void Shown()
    {
        if (_tab.Part.Length > 0) _parts.SelectedIndex = PartOf(_tab.Part);
        _tab.Part = "";
        Find();
    }

    private static int PartOf(string part) => part switch { "saved" => 1, "snippets" => 2, _ => 0 };

    private string[] Names() => [T.History, T.SavedCount(_window.Model.SavedQueries.Count), T.SnippetCount(_window.Model.Snippets.Count)];

    private void ShowPart(int part)
    {
        _part = part;
        _ran.IsVisible = Bar.IsVisible = part == 0;
        _saved.IsVisible = part == 1;
        _clear.IsVisible = part != 2;
        _new.IsVisible = part == 2;
        Foot.IsVisible = part == 0;
        ShowSavedList();
        ShowSnippetList();
        if (part == 0) ShowEntry(_ran.Selected);
        else if (part == 1) ShowSaved(_saved.Selected);
        else ShowSnippet(_snippets.Selected);
    }

    private void ShowSavedList()
    {
        _saved.Show([.. _window.Model.SavedQueries], query => query.Id);
        ShowNames();
    }

    private void ShowSnippetList()
    {
        var snippets = _window.Model.Snippets;
        _snippets.Show([.. snippets], snippet => snippet.Id);
        _snippets.IsVisible = _part == 2 && snippets.Count > 0;
        _noSnippets.IsVisible = _part == 2 && snippets.Count == 0;
        if (_part == 2) ShowSnippet(_snippets.Selected);
        ShowNames();
    }

    private void ShowNames()
    {
        var (names, part) = (Names(), _part);
        if (_parts.ItemsSource is string[] shown && shown.SequenceEqual(names)) return;
        _parts.ItemsSource = names;
        _parts.SelectedIndex = part;
    }

    private static string EngineOf(Snippet snippet) => Providers.Knows(snippet.Provider) ? Providers.Find(snippet.Provider).Name : T.AllEngines;

    private async void Find()
    {
        var number = ++_asked;
        var model = _window.Model;
        var id = _connection.SelectedIndex > 0 && _connection.SelectedIndex <= model.Connections.Count ? model.Connections[_connection.SelectedIndex - 1].Profile.Id : "";
        IReadOnlyList<HistoryEntry> found;
        try
        {
            found = await model.ReadHistoryAsync(_search.Text ?? "", id);
        }
        catch (Exception)
        {
            // The window is closing.
            return;
        }
        if (number != _asked) return;
        found = _state.SelectedIndex switch
        {
            1 => [.. found.Where(entry => entry.Outcome == nameof(QueryOutcome.Complete))],
            2 => [.. found.Where(entry => entry.Outcome is nameof(QueryOutcome.Failed) or nameof(QueryOutcome.Unknown))],
            3 => [.. found.Where(entry => entry.Outcome == nameof(QueryOutcome.Canceled))],
            _ => found,
        };
        _ran.Show(found, entry => entry.Id);
        _count.Text = T.QueryCount(found.Count);
        if (_ran.Selected == null && found.Count > 0) _ran.Selected = found[0];
        if (_ran.IsVisible) ShowEntry(_ran.Selected);
    }

    private async Task ClearAsync()
    {
        await _window.Model.ClearHistoryAsync();
        Find();
    }

    private static Border StateOf(string outcome) => outcome switch
    {
        nameof(QueryOutcome.Complete) => Ui.Badge(T.StateDone, "ok"),
        nameof(QueryOutcome.Canceled) => Ui.Badge(T.StateCanceled),
        nameof(QueryOutcome.Unknown) => Ui.Badge(T.StateUnknown, "warn"),
        _ => Ui.Badge(T.StateFailed, "bad"),
    };

    private void ShowEntry(HistoryEntry? entry)
    {
        _aside.IsVisible = entry != null;
        if (entry == null) return;
        var model = _window.Model;
        var known = model.Connections.FirstOrDefault(connection => connection.Profile.Id == entry.ConnectionId);
        var title = Ui.Spread(Ui.Line($"{T.Moment(entry.Started)} · {T.RowCount(entry.Rows)}", "section"), StateOf(entry.Outcome));
        var details = new List<(string, string)> { (T.Connection, known?.Name ?? entry.Connection) };
        if (entry.Schema.Length > 0) details.Add((T.Schema, entry.Schema));
        if (entry.User.Length > 0) details.Add((T.User, entry.User));
        if (entry.FirstRow is { } first) details.Add((T.FirstRowTime, T.Duration(first)));
        details.Add((T.Total, T.Duration(entry.Elapsed)));
        ShowAside(title, entry.Text, details,
            Ui.Button(T.Open, () => model.OpenHistory(entry), IconKind.CodeXml, "primary"),
            Ui.Button(T.Save, () => _ = model.SaveTextAsync(entry.Text, entry.ConnectionId), IconKind.Bookmark),
            Ui.Button(T.Copy, () => Copy(entry.Text), IconKind.Copy, "sq"));
    }

    private void ShowSaved(SavedQuery? query)
    {
        _aside.IsVisible = query != null;
        if (query == null) return;
        var model = _window.Model;
        ShowAside(Ui.Line(query.Name, "section"), query.Text, [(T.Connection, model.Connections.FirstOrDefault(c => c.Profile.Id == query.ConnectionId)?.Name ?? "—")],
            Ui.Button(T.Open, () => model.OpenSaved(query), IconKind.CodeXml, "primary"),
            Ui.Button(T.Copy, () => Copy(query.Text), IconKind.Copy, "sq"),
            Ui.Button(T.Delete, () => _ = model.DeleteSavedAsync(query), IconKind.Trash2, "sq"));
    }

    private void ShowSnippet(Snippet? snippet)
    {
        _aside.IsVisible = snippet != null;
        if (snippet == null) return;
        var model = _window.Model;
        ShowAside(Ui.Line(snippet.Name, "section"), snippet.Text, [(T.SnippetEngine, EngineOf(snippet))],
            Ui.Button(T.InsertSnippet, () => _window.InsertSnippet(snippet), IconKind.CodeXml, "primary"),
            Ui.Button(T.Edit, () => _ = model.EditSnippetAsync(snippet), IconKind.Pencil),
            Ui.Button(T.Delete, () => _ = model.DeleteSnippetAsync(snippet), IconKind.Trash2, "sq"));
    }

    private void ShowAside(Control title, string sql, List<(string, string)> details, params ReadOnlySpan<Control> actions)
    {
        const int Most = 20_000;
        var code = new SelectableTextBlock { Text = sql.Length > Most ? sql[..Most] + "\n…" : sql, TextWrapping = TextWrapping.Wrap }.With("mono");
        var sections = Ui.Column(0,
            new Border { Child = Ui.Column(12, title, new Border { Child = Ui.Scroll(code), MaxHeight = 360 }.With("code"), Ui.Row(8, actions)) }.With("sec"),
            Ui.Section(Ui.Details([.. details])));
        _aside.Child = Ui.Scroll(sections);
    }

    private async void Copy(string text)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try { await clipboard.SetTextAsync(text); }
        catch (Exception) { /* Another program has the clipboard open. */ }
    }

    private static string OneLine(string text)
    {
        var line = string.Join(' ', (text.Length > 400 ? text[..400] : text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line;
    }
}
