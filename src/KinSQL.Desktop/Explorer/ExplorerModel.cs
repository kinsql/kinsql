using System.Collections.ObjectModel;
using Avalonia.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Stored;

namespace KinSQL.Desktop.Explorer;

public enum ExplorerKind { Connection, Schema, Tables, Views, Table, View, Column, Key, StoredGroup, Stored, Message }

/// <summary>A row of the explorer.</summary>
public sealed partial class ExplorerRow(ExplorerKind kind, ExplorerRow? parent, string name) : ObservableObject
{
    public ExplorerKind Kind { get; } = kind;
    public ExplorerRow? Parent { get; } = parent;
    public string Name { get; } = name;
    [ObservableProperty] public partial string Detail { get; set; } = "";

    /// <summary>What a screen reader says.</summary>
    public override string ToString() => $"{(Kind == ExplorerKind.Connection ? Connection.Name : Name)} {Detail}".Trim();
    public Connection Connection { get; init; } = parent?.Connection!;
    /// <summary>Only for tables, views and what is in them.</summary>
    public SchemaObject? Object { get; init; } = parent?.Object;
    public string Schema { get; init; } = parent?.Schema ?? "";
    /// <summary>What a group has: functions, triggers…</summary>
    public StoredKind StoredKind { get; init; }
    public StoredObject? Stored { get; init; }

    public int Level { get; } = parent == null ? 0 : parent.Level + 1;
    /// <summary>Tables and what is in them have no arrow before them until they are pointed at, so they start further in.</summary>
    public double Indent => 6 + Level * 13;
    public bool CanExpand => Kind is not (ExplorerKind.Column or ExplorerKind.Key or ExplorerKind.Stored or ExplorerKind.Message);
    public bool IsGroup => Kind is ExplorerKind.Tables or ExplorerKind.Views or ExplorerKind.StoredGroup;
    public bool IsStrong => Kind is ExplorerKind.Connection or ExplorerKind.Schema;
    public IconKind Icon => Kind switch
    {
        ExplorerKind.Connection => IconKind.Database,
        ExplorerKind.Schema or ExplorerKind.Tables => IconKind.Layers,
        ExplorerKind.Views or ExplorerKind.View => IconKind.Eye,
        ExplorerKind.Table => IconKind.PanelsTopLeft,
        ExplorerKind.Key => IconKind.Key,
        ExplorerKind.Column => IconKind.Columns3,
        ExplorerKind.StoredGroup => StoredTab.IconOf(StoredKind),
        ExplorerKind.Stored => StoredTab.IconOf(Stored!.Kind),
        _ => IconKind.Info,
    };
    public bool IsTables => Kind == ExplorerKind.Tables;
    public bool IsConnection => Kind == ExplorerKind.Connection;
    public bool IsData => Kind is ExplorerKind.Table or ExplorerKind.View;
    /// <summary>What is cut because there is no room, whole.</summary>
    public string Tip => Stored is { Table.Length: > 0 } ? $"{Name}\n{Stored.Table}" : Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Arrow))]
    public partial bool IsExpanded { get; set; }

    public IconKind Arrow => IsExpanded ? IconKind.ChevronDown : IconKind.ChevronRight;
    [ObservableProperty] public partial bool IsLoading { get; set; }

    /// <summary>Tells the server to stop, while it is being asked what is inside.</summary>
    internal CancellationTokenSource? Loading { get; set; }

    internal List<ExplorerRow> Children { get; set; } = [];
}

/// <summary>
/// Connections, schemas, tables and columns. The rows are in one flat list, so only the visible
/// ones have controls. What is inside each one is asked for when it is opened.
/// </summary>
public sealed partial class ExplorerModel : ViewModel
{
    private readonly ObservableCollection<Connection> _connections;
    private readonly Func<Connection, Task<bool>> _connect;
    private readonly List<ExplorerRow> _roots = [];

    public ExplorerModel(ObservableCollection<Connection> connections, Func<Connection, Task<bool>> connect)
    {
        (_connections, _connect) = (connections, connect);
        _connections.CollectionChanged += (_, _) => SyncRoots();
        SyncRoots();
    }

    public AvaloniaList<ExplorerRow> Rows { get; } = [];

    [ObservableProperty] public partial ExplorerRow? Selected { get; set; }
    [ObservableProperty] public partial string Filter { get; set; } = "";

    partial void OnFilterChanged(string value) => ShowAll();

    private void SyncRoots()
    {
        var known = _roots.ToDictionary(root => root.Connection);
        _roots.Clear();
        foreach (var connection in _connections)
        {
            if (!known.TryGetValue(connection, out var root))
            {
                root = new ExplorerRow(ExplorerKind.Connection, null, connection.Name) { Connection = connection };
                connection.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(Connection.State) && connection.State == ConnectionState.Disconnected) Collapse(root);
                };
            }
            _roots.Add(root);
        }
        ShowAll();
    }

    public async Task ToggleAsync(ExplorerRow row)
    {
        if (row.IsLoading) row.Loading?.Cancel();
        if (!row.CanExpand || row.IsLoading) return;
        if (row.IsExpanded) Collapse(row);
        else await ExpandAsync(row);
    }

    public async Task ExpandAsync(ExplorerRow row)
    {
        if (row.IsExpanded || row.IsLoading) return;
        row.IsLoading = true;
        using var loading = row.Kind == ExplorerKind.StoredGroup ? row.Loading = new() : null;
        try
        {
            if (row.IsConnection && !row.Connection.IsConnected && !await _connect(row.Connection)) return;
            row.Children = await LoadAsync(row, loading?.Token ?? default);
        }
        catch (OperationCanceledException) when (loading is { IsCancellationRequested: true })
        {
            return;
        }
        catch (Exception error)
        {
            row.Children = [new ExplorerRow(ExplorerKind.Message, row, Errors.Describe(error))];
        }
        finally
        {
            row.IsLoading = false;
            row.Loading = null;
        }
        row.IsExpanded = true;
        ShowChildren(row);
        // With only one schema there is nothing to choose, and the tables are what is looked for.
        if (row.IsConnection && row.Children is [{ Kind: ExplorerKind.Schema } only]) await ExpandAsync(only);
        else if (row.Kind == ExplorerKind.Schema && row.Children.FirstOrDefault(child => child.Kind == ExplorerKind.Tables) is { } tables) await ExpandAsync(tables);
    }

    private static async Task<List<ExplorerRow>> LoadAsync(ExplorerRow row, CancellationToken cancel)
    {
        if (row.Connection.Catalog is not { } catalog) return [];
        List<ExplorerRow> rows = row.Kind switch
        {
            ExplorerKind.Connection => [.. (await catalog.SchemasAsync()).Select(schema => new ExplorerRow(ExplorerKind.Schema, row, schema) { Schema = schema })],
            ExplorerKind.Schema => Groups(row, await catalog.ObjectsAsync(row.Schema), catalog.StoredKinds),
            ExplorerKind.StoredGroup => Stored(row, await catalog.StoredAsync(row.Schema, row.StoredKind, cancel)),
            ExplorerKind.Tables or ExplorerKind.Views => [.. (await catalog.ObjectsAsync(row.Schema)).Where(o => o.Kind == ObjectKind.View == (row.Kind == ExplorerKind.Views)).Select(o =>
                new ExplorerRow(o.Kind == ObjectKind.View ? ExplorerKind.View : ExplorerKind.Table, row, o.Name) { Object = o })],
            _ => Columns(row, await catalog.TableAsync(row.Schema, row.Name)),
        };
        var texts = Localization.Texts.Current;
        return rows.Count > 0 ? rows : [new ExplorerRow(ExplorerKind.Message, row, row.Kind == ExplorerKind.StoredGroup && catalog.HidesForbidden ? texts.NothingThatIsSeen : texts.NothingHere)];
    }

    private static List<ExplorerRow> Groups(ExplorerRow row, IReadOnlyList<SchemaObject> objects, IReadOnlyList<StoredKind> stored)
    {
        var views = objects.Count(o => o.Kind == ObjectKind.View);
        var texts = Localization.Texts.Current;
        // Tables are always there, because it is where a new one is made.
        List<ExplorerRow> groups = [new(ExplorerKind.Tables, row, texts.Tables) { Detail = texts.Count(objects.Count - views) }];
        if (views > 0) groups.Add(new(ExplorerKind.Views, row, texts.Views) { Detail = texts.Count(views) });
        // Only the ones that the database has. How many there are is asked when they are opened, so the tables do not wait for it.
        groups.AddRange(stored.Select(kind => new ExplorerRow(ExplorerKind.StoredGroup, row, texts.Names(kind)) { StoredKind = kind }));
        return groups;
    }

    private static List<ExplorerRow> Stored(ExplorerRow row, IReadOnlyList<StoredObject> items)
    {
        var texts = Localization.Texts.Current;
        // To say 0 would be to say that there are none, and the account may not see them.
        row.Detail = items.Count == 0 && row.Connection.Catalog is { HidesForbidden: true } ? "" : texts.Count(items.Count);
        return [.. items.Select(item => new ExplorerRow(ExplorerKind.Stored, row, item.Label)
        {
            Stored = item,
            // A special function is among the others.
            Detail = item.Table.Length > 0 ? item.Table : item.Kind is StoredKind.Aggregate or StoredKind.WindowFunction ? texts.ShortName(item.Kind) : "",
        })];
    }

    private static List<ExplorerRow> Columns(ExplorerRow row, TableInfo table)
    {
        var primary = table.Keys.FirstOrDefault(key => key.IsPrimary)?.Columns ?? [];
        return [.. table.Columns.Select(column => new ExplorerRow(primary.Contains(column.Name) ? ExplorerKind.Key : ExplorerKind.Column, row, column.Name)
        {
            Detail = column.IsNullable ? $"{column.Type} NULL" : column.Type,
        })];
    }

    public void Collapse(ExplorerRow row)
    {
        if (!row.IsExpanded) return;
        row.IsExpanded = false;
        row.Children = [];
        var at = Rows.IndexOf(row);
        if (at >= 0) Rows.RemoveRange(at + 1, CountInside(at));
    }

    public Task RefreshAsync(Connection connection)
    {
        connection.Catalog?.Forget();
        return Rows.FirstOrDefault(row => row.Parent == null && row.Connection == connection) is { } root ? RefreshAsync(root) : Task.CompletedTask;
    }

    /// <summary>Asks again for everything that is open in a connection.</summary>
    public async Task RefreshAsync(ExplorerRow row)
    {
        var root = row;
        while (root.Parent != null) root = root.Parent;
        root.Connection.Catalog?.Forget();
        if (!root.IsExpanded) return;
        // A schema and its groups, by their names.
        var open = root.Children.Where(child => child.IsExpanded)
            .Select(child => (child.Name, Groups: child.Children.Where(group => group.IsExpanded).Select(group => group.Name).ToHashSet())).ToDictionary(child => child.Name, child => child.Groups);
        Collapse(root);
        await ExpandAsync(root);
        foreach (var child in root.Children.ToList())
        {
            if (!open.TryGetValue(child.Name, out var groups)) continue;
            await ExpandAsync(child);
            foreach (var group in child.Children.Where(group => groups.Contains(group.Name)).ToList()) await ExpandAsync(group);
        }
    }

    private int CountInside(int at)
    {
        var level = Rows[at].Level;
        var end = at + 1;
        while (end < Rows.Count && Rows[end].Level > level) end++;
        return end - at - 1;
    }

    private void ShowChildren(ExplorerRow row)
    {
        var at = Rows.IndexOf(row);
        if (at < 0) return;
        Rows.RemoveRange(at + 1, CountInside(at));
        Rows.InsertRange(at + 1, Visible(row.Children));
    }

    private void ShowAll()
    {
        Rows.Clear();
        Rows.AddRange(Visible(_roots));
    }

    /// <summary>The filter is for what has a name of its own in a schema: tables, views, routines… What they are in and what they have inside is shown with them.</summary>
    private IEnumerable<ExplorerRow> Visible(IEnumerable<ExplorerRow> rows)
    {
        foreach (var row in rows)
        {
            if ((row.IsData || row.Stored != null) && !row.Name.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            yield return row;
            if (!row.IsExpanded) continue;
            foreach (var child in Visible(row.Children)) yield return child;
        }
    }
}
