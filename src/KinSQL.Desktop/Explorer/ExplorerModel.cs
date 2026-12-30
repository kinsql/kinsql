using System.Collections.ObjectModel;
using Avalonia.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Explorer;

public enum ExplorerKind { Connection, Schema, Table, View, Column, Key, Message }

/// <summary>A row of the explorer.</summary>
public sealed partial class ExplorerRow(ExplorerKind kind, ExplorerRow? parent, string name) : ObservableObject
{
    public ExplorerKind Kind { get; } = kind;
    public ExplorerRow? Parent { get; } = parent;
    public string Name { get; } = name;
    public string Detail { get; init; } = "";
    public Connection Connection { get; init; } = parent?.Connection!;
    /// <summary>Only for tables, views and what is in them.</summary>
    public SchemaObject? Object { get; init; } = parent?.Object;
    public string Schema { get; init; } = parent?.Schema ?? "";

    public int Level { get; } = parent == null ? 0 : parent.Level + 1;
    public double Indent => Level * 14;
    public bool CanExpand => Kind is ExplorerKind.Connection or ExplorerKind.Schema or ExplorerKind.Table or ExplorerKind.View;
    public bool IsConnection => Kind == ExplorerKind.Connection;
    public bool IsData => Kind is ExplorerKind.Table or ExplorerKind.View;

    [ObservableProperty] public partial bool IsExpanded { get; set; }
    [ObservableProperty] public partial bool IsLoading { get; set; }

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
        if (!row.CanExpand || row.IsLoading) return;
        if (row.IsExpanded) Collapse(row);
        else await ExpandAsync(row);
    }

    public async Task ExpandAsync(ExplorerRow row)
    {
        if (row.IsExpanded || row.IsLoading) return;
        row.IsLoading = true;
        try
        {
            if (row.IsConnection && !row.Connection.IsConnected && !await _connect(row.Connection)) return;
            row.Children = await LoadAsync(row);
        }
        catch (Exception error)
        {
            row.Children = [new ExplorerRow(ExplorerKind.Message, row, Errors.Describe(error))];
        }
        finally
        {
            row.IsLoading = false;
        }
        row.IsExpanded = true;
        ShowChildren(row);
        // With only one schema there is nothing to choose.
        if (row.IsConnection && row.Children is [{ Kind: ExplorerKind.Schema } only]) await ExpandAsync(only);
    }

    private static async Task<List<ExplorerRow>> LoadAsync(ExplorerRow row)
    {
        if (row.Connection.Catalog is not { } catalog) return [];
        List<ExplorerRow> rows = row.Kind switch
        {
            ExplorerKind.Connection => [.. (await catalog.SchemasAsync()).Select(schema => new ExplorerRow(ExplorerKind.Schema, row, schema) { Schema = schema })],
            ExplorerKind.Schema => [.. (await catalog.ObjectsAsync(row.Schema)).Select(o =>
                new ExplorerRow(o.Kind == ObjectKind.View ? ExplorerKind.View : ExplorerKind.Table, row, o.Name) { Object = o })],
            _ => Columns(row, await catalog.TableAsync(row.Schema, row.Name)),
        };
        return rows.Count > 0 ? rows : [new ExplorerRow(ExplorerKind.Message, row, Localization.Texts.Current.NothingHere)];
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

    /// <summary>Asks again for everything that is open in a connection.</summary>
    public async Task RefreshAsync(ExplorerRow row)
    {
        var root = row;
        while (root.Parent != null) root = root.Parent;
        root.Connection.Catalog?.Forget();
        if (!root.IsExpanded) return;
        var open = root.Children.Where(child => child.IsExpanded).Select(child => child.Name).ToHashSet();
        Collapse(root);
        await ExpandAsync(root);
        foreach (var child in root.Children.Where(child => open.Contains(child.Name)).ToList()) await ExpandAsync(child);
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

    /// <summary>The filter is for tables and views. What they are in and what they have inside is shown with them.</summary>
    private IEnumerable<ExplorerRow> Visible(IEnumerable<ExplorerRow> rows)
    {
        foreach (var row in rows)
        {
            if (row.IsData && !row.Name.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            yield return row;
            if (!row.IsExpanded) continue;
            foreach (var child in Visible(row.Children)) yield return child;
        }
    }
}
