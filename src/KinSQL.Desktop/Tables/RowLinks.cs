using Avalonia.Controls;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Results;
using KinSQL.Core.Structure;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Results;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Tables;

/// <summary>From the selected row of a table, goes to the ones that a foreign key joins to it. It only reads.</summary>
internal sealed class RowLinks
{
    private static readonly Texts T = Texts.Current;

    private readonly TableTab _tab;
    private readonly MainWindow _window;
    private readonly ResultGrid _grid;
    private IReadOnlyList<RowLink> _links = [];
    private (ResultStore? Store, long Row, int Column) _about;
    private bool _isGoing;

    public RowLinks(TableTab tab, MainWindow window, ResultGrid grid)
    {
        (_tab, _window, _grid) = (tab, window, grid);
        grid.MoreActions = MenuItems;
        grid.View.LinkPressed = column => _ = FollowAsync(column);
        // What was said is of another cell.
        grid.Chosen += () => { if (Notice.Text.Length > 0 && _about != Selected) Say(""); };
    }

    /// <summary>Why a key was not followed, or what is being done.</summary>
    public (string Text, bool IsProblem) Notice { get; private set; } = ("", false);
    public event Action? Changed;

    private (ResultStore? Store, long Row, int Column) Selected => (_grid.Store, _grid.SelectedRow, _grid.SelectedColumn);

    private void Say(string text, bool isProblem = false)
    {
        if (Notice == (text, isProblem)) return;
        (Notice, _about) = ((text, isProblem), Selected);
        Changed?.Invoke();
    }

    /// <summary>Marks the cells that can be followed.</summary>
    public void Show(TableDetails details)
    {
        _links = RowLink.Of(details);
        _grid.View.Links = _links.SelectMany(link => link.From).Distinct().ToDictionary(column => column, column => LinksOf(column) is [var only] ? T.FollowTo(NameOf(only.Target)) : T.FollowToOne(string.Join(", ", LinksOf(column).Select(link => NameOf(link.Target)).Distinct())));
    }

    private IReadOnlyList<RowLink> LinksOf(string column) => [.. _links.Where(link => link.From.Contains(column))];

    /// <summary>The schema is only said if it is another one.</summary>
    private string NameOf(SchemaObject table) => table.Schema == _tab.Item.Schema ? table.Name : $"{table.Schema}.{table.Name}";

    private List<MenuItem> MenuItems()
    {
        var items = new List<MenuItem>();
        if (_tab.IsView || _grid.Store is not { } store) return items;
        foreach (var link in LinksOf(store.Columns[_grid.SelectedColumn].Name))
            items.Add(Ui.Item(T.FollowTo(NameOf(link.Target)), IconKind.ExternalLink, () => _ = GoAsync(link, Selected), note: LinkChooser.ColumnsOf(link)));
        items.Add(Ui.Item(T.SeeReferring, IconKind.Link, () => _ = SeeReferringAsync()));
        return items;
    }

    public Task FollowAsync() => FollowAsync(_grid.SelectedColumn);

    /// <summary>Follows the key of a column. If there are several, or the column has none, the user chooses among them.</summary>
    private async Task FollowAsync(int column)
    {
        var from = Selected;
        if (_links.Count == 0) Say(T.NoKeys);
        else if (!IsRow(from)) Say(T.SelectARow);
        else if (LinksOf(from.Store!.Columns[column].Name) is [var only]) await GoAsync(only, from);
        else
        {
            var some = LinksOf(from.Store!.Columns[column].Name) is { Count: > 0 } own ? own : _links;
            if (await _window.ChooseLinkAsync(new(T.KeysOfRow, Describe(from), _ => Task.FromResult(some), T.NoKeys)) is { } link) await GoAsync(link, from);
        }
    }

    /// <summary>Asks for one of the keys that refer to the table, and shows its rows. They are only looked for when the user asks.</summary>
    public async Task SeeReferringAsync()
    {
        var from = Selected;
        if (_tab.IsView) Say(T.NothingRefers);
        else if (!IsRow(from)) Say(T.SelectARow);
        else if (_tab.Connection is { } connection && await ConnectAsync(connection) is { } catalog)
        {
            var request = new LinkRequest(T.ReferringTitle, Describe(from), cancel => catalog.ReferringAsync(_tab.Item, cancel), T.NothingRefers, connection.Provider.IsFile ? "" : T.ReferringNote);
            if (await _window.ChooseLinkAsync(request) is { } link) await GoAsync(link, from);
        }
    }

    private static bool IsRow((ResultStore? Store, long Row, int Column) cell) => cell is { Store: { Columns.Count: > 0 }, Row: >= 0 };

    private string Describe((ResultStore? Store, long Row, int Column) cell) => $"{NameOf(_tab.Item)} · {T.RowNumber(cell.Row + 1)}";

    private async Task<Catalog?> ConnectAsync(Connection connection)
    {
        if (!connection.IsConnected && !await _window.Model.ConnectAsync(connection)) Say(T.NotConnectedYet, true);
        return connection.Catalog;
    }

    private async Task GoAsync(RowLink link, (ResultStore? Store, long Row, int Column) from)
    {
        // The rows could be others while the user was choosing.
        if (_isGoing || from.Store is not { } store || _grid.Store != store || _tab is not { Details: { } source, Connection: { } connection }) return;
        if (!IsSaved(link, store, from.Row))
        {
            Say(T.KeyNotSaved);
            return;
        }
        if (!store.TryRead(from.Row, out var row)) return;
        _isGoing = true;
        try
        {
            var dialect = connection.Provider.Dialect;
            IReadOnlyList<RowFilter> filters = [];
            var (values, problem, column) = link.Read(dialect, row, store.Columns);
            if (problem == LinkProblem.None)
            {
                Say(T.Loading);
                if (await ConnectAsync(connection) is not { } catalog) return;
                (filters, problem, column) = link.Find(dialect, values, source, await catalog.InspectAsync(link.Target));
            }
            Say(problem switch
            {
                LinkProblem.None => "",
                LinkProblem.HasNull => T.KeyHasNull(column, link.IsReferring),
                LinkProblem.NotShown => T.KeyNotShown(column),
                LinkProblem.NoTarget => T.KeyNoTarget(NameOf(link.Target)),
                _ => T.KeyNotExact(column),
            });
            // The user can be looking at something else by now.
            if (problem == LinkProblem.None && _window.Model.SelectedTab == _tab) await _window.Model.FollowAsync(_tab, link.Target, filters);
        }
        catch (Exception error)
        {
            Say(Errors.Describe(error), true);
        }
        finally
        {
            _isGoing = false;
        }
    }

    /// <summary>What is not saved is not in the server, so nothing can refer to it.</summary>
    private bool IsSaved(RowLink link, ResultStore store, long row)
    {
        if (row >= store.RowCount) return false;
        if (_grid.Edits is not { } edits) return true;
        for (var i = 0; i < store.Columns.Count; i++) if (link.From.Contains(store.Columns[i].Name, StringComparer.OrdinalIgnoreCase) && edits.TryGet(row, i, out _)) return false;
        return true;
    }
}
