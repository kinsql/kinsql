using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Results;

namespace KinSQL.Desktop.Results;

public enum RowState { Same, Changed, Deleted, Added }

/// <summary>
/// The changes to a result that are not saved yet. The new rows come after the ones of the result.
/// </summary>
public sealed class RowEdits(EditableTable table, ResultStore store)
{
    private readonly SortedDictionary<long, Dictionary<int, string?>> _changed = [];
    private readonly SortedSet<long> _deleted = [];
    private readonly List<Dictionary<int, string?>> _added = [];

    public EditableTable Table { get; } = table;
    public event Action? Changed;

    public int Count => _changed.Count + _deleted.Count + _added.Count;
    public int Added => _added.Count;
    public int Edited => _changed.Count;
    public int Deleted => _deleted.Count;

    public RowState State(long row) =>
        row >= store.RowCount ? RowState.Added : _deleted.Contains(row) ? RowState.Deleted : _changed.ContainsKey(row) ? RowState.Changed : RowState.Same;

    /// <summary>The new value of a cell. For a new row without a value, the server gives the default one.</summary>
    public bool TryGet(long row, int column, out string? value)
    {
        var values = row >= store.RowCount ? _added[(int)(row - store.RowCount)] : _changed.GetValueOrDefault(row);
        value = null;
        return values != null && values.TryGetValue(column, out value);
    }

    public bool CanEdit(long row, int column) =>
        Table.CanEdit(column) && State(row) switch
        {
            RowState.Added => true,
            RowState.Deleted => false,
            _ => store.TryRead(row, out var cells) && Table.HasKey(cells),
        };

    public void Set(long row, int column, string? value)
    {
        if (row >= store.RowCount) _added[(int)(row - store.RowCount)][column] = value;
        else
        {
            var values = _changed.TryGetValue(row, out var known) ? known : _changed[row] = [];
            if (IsOriginal(row, column, value)) values.Remove(column);
            else values[column] = value;
            if (values.Count == 0) _changed.Remove(row);
        }
        Changed?.Invoke();
    }

    private bool IsOriginal(long row, int column, string? value)
    {
        if (!store.TryRead(row, out var view)) return false;
        var cells = view.Cells();
        for (var i = 0; i <= column; i++) cells.Next();
        return cells.IsNull ? value == null : value != null && cells.Text() == value;
    }

    /// <returns>Where the new row is.</returns>
    public long Add()
    {
        _added.Add([]);
        Changed?.Invoke();
        return store.RowCount + _added.Count - 1;
    }

    /// <summary>A new row goes away. Another one is marked, or not any more if it was.</summary>
    /// <returns>False if the row cannot be told from others.</returns>
    public bool Delete(long row)
    {
        if (row >= store.RowCount) _added.RemoveAt((int)(row - store.RowCount));
        else if (!_deleted.Remove(row))
        {
            if (!store.TryRead(row, out var cells) || !Table.HasKey(cells)) return false;
            _changed.Remove(row);
            _deleted.Add(row);
        }
        Changed?.Invoke();
        return true;
    }

    public void Clear()
    {
        _changed.Clear();
        _deleted.Clear();
        _added.Clear();
        Changed?.Invoke();
    }

    /// <summary>What has to run. First what is deleted, so that its keys can be used again.</summary>
    /// <returns>Each edit with its row.</returns>
    /// <exception cref="FormatException">A value is not valid.</exception>
    public List<(long Row, RowEdit Edit)> ToEdits()
    {
        var edits = new List<(long, RowEdit)>();
        foreach (var row in _deleted) edits.Add((row, Table.Delete(Read(row))));
        foreach (var (row, values) in _changed) edits.Add((row, Table.Update(Read(row), values)));
        for (var i = 0; i < _added.Count; i++) edits.Add((store.RowCount + i, Table.Insert(_added[i])));
        return edits;
    }

    private RowView Read(long row) => store.TryRead(row, out var view) ? view : throw new InvalidOperationException("The row is not in the result");
}
