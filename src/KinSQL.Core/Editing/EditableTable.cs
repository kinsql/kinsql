using KinSQL.Core.Connections;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;

namespace KinSQL.Core.Editing;

public enum NotEditableReason
{
    /// <summary>The rows of the result are not rows of one table.</summary>
    NotOneTable,
    /// <summary>The table has no primary or unique key, so a row cannot be told from another.</summary>
    NoKey,
    /// <summary>The key is not in the result.</summary>
    KeyNotShown,
    /// <summary>The engine of the table cannot undo, so an edit could stay half done.</summary>
    CannotUndo,
}

/// <summary>The table that a result comes from, and how to change its rows.</summary>
public sealed class EditableTable
{
    private readonly SqlDialect _dialect;
    private readonly int[] _shown;

    private EditableTable(SqlDialect dialect, string schema, string table, TableColumn?[] columns, int[] key)
    {
        (_dialect, Schema, Table, Columns, Key) = (dialect, schema, table, columns, key);
        _shown = [.. Enumerable.Range(0, columns.Length).Where(i => columns[i] != null)];
    }

    public string Schema { get; }
    public string Table { get; }

    /// <summary>For each column of the result, the one of the table, or null if it is something else.</summary>
    public IReadOnlyList<TableColumn?> Columns { get; }

    /// <summary>The columns of the result that say which row it is.</summary>
    public IReadOnlyList<int> Key { get; }

    /// <summary>The table that a query reads, as it is written, or an empty text if it is not only one.</summary>
    public static string NameIn(string sql, SqlDialect dialect) => TableQuery.Read(sql, dialect.Syntax) is not { } query ? ""
        : (query.Schema.Length > 0 ? dialect.Write(dialect.Resolve(query.Schema, query.IsSchemaQuoted)) + "." : "") + dialect.Write(dialect.Resolve(query.Table, query.IsTableQuoted));

    /// <param name="findSchema">Says where the server finds a table if its schema is not written. Null is for a temporary one, that other connections do not see.</param>
    /// <param name="describe">Gives a table without columns if there is none.</param>
    public static async Task<(EditableTable? Table, NotEditableReason Reason)> FindAsync(
        string sql, SqlDialect dialect, Func<string, Task<string?>> findSchema, IReadOnlyList<ResultColumn> result, Func<string, string, Task<TableInfo>> describe)
    {
        if (TableQuery.Read(sql, dialect.Syntax) is not { } query) return (null, NotEditableReason.NotOneTable);
        var name = dialect.Resolve(query.Table, query.IsTableQuoted);
        var schema = query.Schema.Length > 0 ? dialect.Resolve(query.Schema, query.IsSchemaQuoted) : await findSchema(name);
        if (schema == null) return (null, NotEditableReason.NotOneTable);
        var info = await describe(schema, name);
        if (info.Columns.Count == 0 || Match(query, info, dialect, result) is not { } columns) return (null, NotEditableReason.NotOneTable);
        if (info.Keys.Count == 0) return (null, NotEditableReason.NoKey);
        if (!info.CanUndo) return (null, NotEditableReason.CannotUndo);

        var keys = info.Keys.OrderBy(key => !key.IsPrimary).ThenBy(key => key.Columns.Any(column => info.Columns.First(c => c.Name == column).IsNullable));
        foreach (var key in keys)
        {
            var at = key.Columns.Select(column => Array.FindIndex(columns, c => c?.Name == column)).ToArray();
            if (at.All(i => i >= 0)) return (new(dialect, schema, name, columns, at), default);
        }
        return (null, NotEditableReason.KeyNotShown);
    }

    /// <returns>Null if the result does not have the columns that the text says.</returns>
    private static TableColumn?[]? Match(TableQuery query, TableInfo info, SqlDialect dialect, IReadOnlyList<ResultColumn> result)
    {
        var columns = new List<TableColumn?>();
        var used = new HashSet<string>();
        foreach (var selected in query.Columns)
        {
            if (selected.IsStar)
            {
                foreach (var column in info.Columns)
                {
                    if (columns.Count >= result.Count || result[columns.Count].Name != column.Name) return null;
                    // The same column twice could be given two different values.
                    columns.Add(used.Add(column.Name) ? column : null);
                }
                continue;
            }
            if (columns.Count >= result.Count) return null;
            TableColumn? found = null;
            if (selected.Name != null)
            {
                var name = dialect.Resolve(selected.Name, selected.IsQuoted);
                var comparison = dialect.ColumnsIgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                found = info.Columns.FirstOrDefault(column => column.Name.Equals(name, comparison));
                if (found != null && !result[columns.Count].Name.Equals(selected.Header, StringComparison.OrdinalIgnoreCase)) return null;
            }
            columns.Add(found != null && used.Add(found.Name) ? found : null);
        }
        return columns.Count == result.Count ? [.. columns] : null;
    }

    /// <summary>Whether the value of this column can be written.</summary>
    public bool CanEdit(int column) => Columns[column] is { IsGenerated: false };

    /// <summary>Whether the values of the key say which row it is.</summary>
    public bool HasKey(RowView row)
    {
        var cells = row.Cells();
        for (var i = 0; i < Columns.Count; i++)
        {
            cells.Next();
            if (cells.IsNull && Key.Contains(i)) return false;
        }
        return true;
    }

    private string Name => $"{_dialect.Write(Schema)}.{_dialect.Write(Table)}";
    private string NameOf(int column) => _dialect.Write(Columns[column]!.Name);

    /// <param name="values">For each column of the result that changes, its new value. Null is NULL.</param>
    public RowEdit Update(RowView row, IReadOnlyDictionary<int, string?> values)
    {
        var binary = BinaryCells(row);
        var sets = values.OrderBy(value => value.Key).Select(value => $"{NameOf(value.Key)} = {New(value.Key, value.Value, binary[value.Key])}");
        var key = KeyOf(row);
        foreach (var i in Key)
        {
            if (values.TryGetValue(i, out var value)) key[i] = New(i, value, binary[i]);
        }
        return Edit(row, $"UPDATE {Name} SET {string.Join(", ", sets)} WHERE {Where(row)}") with { Written = Written(values, key) };
    }

    private WrittenRow? Written(IReadOnlyDictionary<int, string?> values, Dictionary<int, string> key)
    {
        // These have many ways to write the same.
        var compared = values.Where(value => Columns[value.Key]!.Type is not ("boolean" or "jsonb")).OrderBy(value => value.Key).ToList();
        if (compared.Count == 0 || Key.Any(i => !key.TryGetValue(i, out var value) || value == "NULL")) return null;
        return new($"SELECT {string.Join(", ", compared.Select(value => NameOf(value.Key)))} FROM {Name} WHERE {Where(key)}",
            compared.ConvertAll(value => (Columns[value.Key]!.Name, value.Value)));
    }

    public RowEdit Delete(RowView row) => Edit(row, $"DELETE FROM {Name} WHERE {Where(row)}");

    /// <param name="values">The columns that are not here get their default value.</param>
    public RowEdit Insert(IReadOnlyDictionary<int, string?> values)
    {
        var given = values.OrderBy(value => value.Key).ToList();
        var sql = given.Count == 0
            ? $"INSERT INTO {Name} {_dialect.DefaultRow}"
            : $"INSERT INTO {Name} ({string.Join(", ", given.Select(value => NameOf(value.Key)))}) VALUES ({string.Join(", ", given.Select(value => New(value.Key, value.Value, false)))})";
        return new(sql, null, default, []) { Written = Written(values, given.Where(value => Key.Contains(value.Key)).ToDictionary(value => value.Key, value => New(value.Key, value.Value, false))) };
    }

    private RowEdit Edit(RowView row, string sql)
    {
        // Not only the key and what changes: the user decided looking at the whole row.
        var check = $"SELECT {string.Join(", ", _shown.Select(NameOf))} FROM {Name} WHERE {Where(row)}{_dialect.LockRows}";
        var original = new RowWriter();
        var cells = row.Cells();
        for (var i = 0; i < Columns.Count; i++)
        {
            cells.Next();
            if (Columns[i] == null) continue;
            if (cells.IsNull) original.Null();
            else if (cells.IsBinary) original.Bytes(cells.Value);
            else original.Utf8(cells.Value);
        }
        return new(sql, check, original.Row.ToArray(), [.. _shown.Select(i => Columns[i]!.Name)]);
    }

    private string Where(RowView row) => Where(KeyOf(row));

    private string Where(Dictionary<int, string> key) => string.Join(" AND ", Key.Select(i => $"{NameOf(i)} = {key[i]}"));

    private Dictionary<int, string> KeyOf(RowView row)
    {
        var values = new Dictionary<int, string>();
        var cells = row.Cells();
        for (var i = 0; i < Columns.Count; i++)
        {
            cells.Next();
            if (!Key.Contains(i)) continue;
            if (cells.IsNull) throw new InvalidOperationException("The key of the row has a NULL");
            values[i] = _dialect.Literal(cells.Text(), cells.IsBinary, Columns[i]!.Type);
        }
        return values;
    }

    private string New(int column, string? value, bool wasBinary)
    {
        var type = Columns[column]!.Type;
        if (value == null) return "NULL";
        return _dialect.Literal(value, _dialect.IsBinary(type, value) || (wasBinary && value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)), type);
    }

    private bool[] BinaryCells(RowView row)
    {
        var result = new bool[Columns.Count];
        var cells = row.Cells();
        for (var i = 0; i < result.Length; i++)
        {
            cells.Next();
            result[i] = cells.IsBinary;
        }
        return result;
    }
}
