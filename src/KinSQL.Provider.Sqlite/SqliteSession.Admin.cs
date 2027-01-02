using KinSQL.Core.Admin;
using KinSQL.Core.Connections;
using KinSQL.Core.Sql;

namespace KinSQL.Provider.Sqlite;

internal sealed partial class SqliteSession
{
    public override bool CanMeasurePlans => false;

    /// <summary>It says the steps, and never how long they take.</summary>
    protected override async Task<QueryPlan> ReadPlanAsync(SqlQuery query, bool measure, CancellationToken cancel)
    {
        if (measure) throw new NotSupportedException();
        var rows = await ListAsync(query.After("EXPLAIN QUERY PLAN "), cancel);
        var children = rows.ToLookup(row => row[1]!, row => row);
        return new(Under("0"), false, string.Join('\n', Lines("0", 0)));

        List<PlanNode> Under(string parent) => [.. children[parent].Select(row => Node(row[3]!) with { Children = Under(row[0]!) })];
        IEnumerable<string> Lines(string parent, int level) => children[parent].SelectMany(row => Lines(row[0]!, level + 1).Prepend(new string(' ', level * 2) + row[3]));
    }

    private static PlanNode Node(string text)
    {
        var words = text.Split(' ');
        if (words[0] is not ("SCAN" or "SEARCH") || words.Length < 2) return new(text.Contains("ORDER BY", StringComparison.Ordinal) ? PlanKind.Sort : text.Contains("GROUP BY", StringComparison.Ordinal) || text.Contains("DISTINCT", StringComparison.Ordinal) ? PlanKind.Group : PlanKind.Other, text, "");
        var index = "";
        if (text.IndexOf("INDEX ", StringComparison.Ordinal) is > 0 and var at) index = text[(at + 6)..].Split(' ')[0];
        else if (text.Contains("PRIMARY KEY", StringComparison.Ordinal)) index = "PRIMARY KEY";
        var match = text.EndsWith(')') && text.LastIndexOf(" (", StringComparison.Ordinal) is > 0 and var open ? text[(open + 2)..^1] : "";
        // Old versions write SCAN TABLE t.
        var table = words[1] == "TABLE" && words.Length > 2 ? words[2] : words[1];
        return new(words[0] == "SEARCH" || index.Length > 0 ? PlanKind.IndexScan : PlanKind.Scan, words[0], index.Length > 0 ? $"{table} · {index}" : table) { Table = table, Index = index, Match = match };
    }

    /// <summary>How much each table takes is only known with a part of SQLite that is not in this one.</summary>
    public override async Task<DatabaseStatistics> MeasureAsync(string schema, CancellationToken cancel = default)
    {
        async Task<long?> Ask(string what) => Integer((await ListAsync($"PRAGMA {Dialect.Quote(schema)}.{what}", [], cancel))[0][0]);
        var page = await Ask("page_size");
        var tables = new List<TableSize>();
        foreach (var table in await ListObjectsAsync(schema, cancel))
        {
            if (table.Kind == ObjectKind.Table) tables.Add(new(table.Name, await EstimateRowsAsync(schema, table.Name, cancel), null, null));
        }
        return new([.. tables.OrderByDescending(table => table.Rows)]) { TotalBytes = await Ask("page_count") * page, FreeBytes = await Ask("freelist_count") * page };
    }

    public override async Task<SchemaModel> ReadModelAsync(string schema, CancellationToken cancel = default)
    {
        const string where = "WHERE m.type = 'table' AND m.name NOT LIKE 'sqlite\\_%' ESCAPE '\\'";
        var from = $"FROM {Dialect.Quote(schema)}.sqlite_schema m";
        var columns = await ListAsync($"SELECT m.name, x.name, x.type, x.pk > 0 {from} JOIN pragma_table_xinfo(m.name, @p0) x {where} ORDER BY m.name COLLATE NOCASE, x.cid", [schema], cancel);
        var links = await ListAsync($"SELECT f.id, m.name, f.\"from\", f.\"table\", f.\"to\", f.on_update, f.on_delete, f.seq {from} JOIN pragma_foreign_key_list(m.name, @p0) f {where} ORDER BY m.name COLLATE NOCASE, f.id, f.seq", [schema], cancel);
        var unique = await ListAsync($"SELECT m.name, l.name, i.name {from} JOIN pragma_index_list(m.name, @p0) l JOIN pragma_index_info(l.name, @p0) i {where} AND l.\"unique\" AND NOT l.partial AND i.name IS NOT NULL", [schema], cancel);
        // A key with no columns goes to the primary one, and names are the same with other capitals.
        var primary = columns.Where(row => row[3] == "1").ToLookup(row => row[0]!, row => row[1]!, StringComparer.OrdinalIgnoreCase);
        var names = columns.Select(row => row[0]!).Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(name => name, StringComparer.OrdinalIgnoreCase);
        return SchemaModel.Join(columns.ConvertAll(row => (row[0]!, row[1]!, row[2]!, row[3] == "1")),
            links.ConvertAll(row => new[] { $"{row[1]} → {row[3]}{(row[0] == "0" ? "" : $" ({row[0]})")}", row[1]!, row[2]!, schema, names.GetValueOrDefault(row[3]!, row[3]!), row[4] ?? primary[row[3]!].ElementAtOrDefault((int)Integer(row[7])!) ?? "", row[5]!, row[6]! }),
            [.. unique.Select(row => (row[0]!, row[1]!, row[2]!)), .. columns.Where(row => row[3] == "1").Select(row => (row[0]!, "", row[1]!))]);
    }
}
