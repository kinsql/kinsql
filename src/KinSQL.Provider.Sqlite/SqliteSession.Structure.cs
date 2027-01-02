using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Sql;
using KinSQL.Core.Structure;
using Microsoft.Data.Sqlite;
using static SQLitePCL.raw;

namespace KinSQL.Provider.Sqlite;

internal sealed partial class SqliteSession
{
    private string List(string schema) => $"{Dialect.Quote(schema)}.sqlite_schema";

    public override async Task<TableDetails> InspectAsync(SchemaObject item, CancellationToken cancel = default)
    {
        string[] name = [item.Name, item.Schema];
        var table = await DescribeAsync(item.Schema, item.Name, cancel);
        var indexes = await ListAsync("""
            SELECT l.name, l."unique", l.origin, l.partial, i.name, i."desc" FROM pragma_index_list(@p0, @p1) l JOIN pragma_index_xinfo(l.name, @p1) i ON i.key
            ORDER BY l.origin <> 'pk', l.name, i.seqno
            """, name, cancel);
        var texts = (await ListAsync($"SELECT name, sql FROM {List(item.Schema)} WHERE type = 'index' AND tbl_name = @p0 COLLATE NOCASE AND sql IS NOT NULL", [item.Name], cancel)).ToDictionary(row => row[0]!, row => row[1]!);
        var foreign = await ListAsync("SELECT id, \"table\", \"from\", \"to\", on_update, on_delete FROM pragma_foreign_key_list(@p0, @p1) ORDER BY id DESC, seq", name, cancel);
        var all = await ListAsync($"SELECT name, type, sql FROM {List(item.Schema)} WHERE type IN ('table', 'view')", [], cancel);
        var references = await ListAsync($"SELECT DISTINCT m.name FROM {List(item.Schema)} m JOIN pragma_foreign_key_list(m.name, @p1) f WHERE m.type = 'table' AND f.\"table\" = @p0 COLLATE NOCASE AND m.name <> @p0 COLLATE NOCASE ORDER BY 1", name, cancel);

        var constraints = new List<TableConstraint>();
        foreach (var key in table.Keys)
            constraints.Add(new(key.IsPrimary ? "" : key.Name, key.IsPrimary ? ConstraintKind.Primary : ConstraintKind.Unique, key.Columns, $"{(key.IsPrimary ? "PRIMARY KEY" : "UNIQUE")} ({string.Join(", ", key.Columns.Select(Dialect.Write))})"));
        // A unique index that was made by itself is not one.
        constraints.RemoveAll(constraint => constraint.Kind == ConstraintKind.Unique && texts.ContainsKey(constraint.Name));
        foreach (var key in foreign.GroupBy(row => row[0]!))
        {
            var (columns, first) = (key.Select(row => row[2]!).ToList(), key.First());
            // Without them, it goes to the primary key of the other table.
            var to = key.Where(row => row[3] != null).Select(row => row[3]!).ToList();
            // It can be written with other capitals than the ones of the table.
            var other = all.FirstOrDefault(row => row[1] == "table" && row[0]!.Equals(first[1], StringComparison.OrdinalIgnoreCase))?[0] ?? first[1]!;
            var target = new ForeignTarget(item.Schema, other, to, first[4]!, first[5]!);
            constraints.Add(new("", ConstraintKind.Foreign, columns, $"FOREIGN KEY ({string.Join(", ", columns.Select(Dialect.Write))}) REFERENCES {Dialect.Write(target.Table)}{(to.Count > 0 ? $" ({string.Join(", ", to.Select(Dialect.Write))})" : "")}"
                + (target.OnUpdate == "NO ACTION" ? "" : $" ON UPDATE {target.OnUpdate}") + (target.OnDelete == "NO ACTION" ? "" : $" ON DELETE {target.OnDelete}"), target));
        }
        var own = all.FirstOrDefault(row => row[0]!.Equals(item.Name, StringComparison.OrdinalIgnoreCase));
        if (own is [_, "table", { } sql]) constraints.AddRange(Checks(sql, table));
        return new(table.Columns)
        {
            Indexes = [.. indexes.GroupBy(row => row[0]!).Select(index =>
            {
                var (first, text) = (index.First(), texts.GetValueOrDefault(index.Key, ""));
                var written = text.Length > 0 ? SqlParts.Items(text, Dialect.Syntax) : [];
                return new TableIndex(index.Key, [.. index.Select((row, i) => new IndexPart(row[4] ?? (i < written.Count ? written[i] : "?"), row[4] == null, row[5] == "1"))], "", first[2] == "pk", first[1] == "1",
                    Condition: first[3] == "1" ? ConditionOf(text) : "", IsOfConstraint: first[2] != "c");
            })],
            Constraints = constraints,
            Dependents = [.. all.Where(row => row[1] == "view" && row != own && SqlParts.Mentions(row[2] ?? "", item.Name, Dialect.Syntax)).Select(row => new SchemaObject(item.Schema, row[0]!, ObjectKind.View))],
            DependsOn = item.Kind != ObjectKind.View || own is not [_, _, { } text] ? [] : [.. all.Where(row => row != own && SqlParts.Mentions(text, row[0]!, Dialect.Syntax)).Select(row => new SchemaObject(item.Schema, row[0]!, row[1] == "view" ? ObjectKind.View : ObjectKind.Table))],
            ReferencedBy = references.ConvertAll(row => new SchemaObject(item.Schema, row[0]!, ObjectKind.Table)),
        };
    }

    private const string Collation = "kinsql_collation";

    /// <summary>How a column compares its texts. SQLite only says it to a program.</summary>
    private static void AddCollation(System.Data.Common.DbConnection connection)
    {
        var database = (SqliteConnection)connection;
        database.CreateFunction<string, string, string, string?>(Collation, (schema, table, column) =>
            sqlite3_table_column_metadata(database.Handle!, schema, table, column, out _, out var name, out _, out _, out _) == SQLITE_OK ? name : null);
    }

    public override async Task<IReadOnlyList<RowLink>> ListReferringAsync(SchemaObject item, CancellationToken cancel = default)
    {
        var own = await DescribeAsync(item.Schema, item.Name, cancel);
        var primary = own.Keys.FirstOrDefault(key => key.IsPrimary)?.Columns ?? [];
        var rows = await ListAsync($"""
            SELECT m.name, f.id, f."from", f."to", {Collation}(@p1, m.name, f."from") FROM {List(item.Schema)} m JOIN pragma_foreign_key_list(m.name, @p1) f
            WHERE m.type = 'table' AND f."table" = @p0 COLLATE NOCASE ORDER BY m.name COLLATE NOCASE, m.name, f.id DESC, f.seq
            """, [item.Name, item.Schema], cancel);
        var collations = rows.Count == 0 ? [] : (await ListAsync($"SELECT name, {Collation}(@p1, @p0, name) FROM pragma_table_xinfo(@p0, @p1)", [item.Name, item.Schema], cancel)).ToDictionary(row => row[0]!, row => row[1], StringComparer.OrdinalIgnoreCase);
        var links = new List<RowLink>();
        foreach (var key in rows.GroupBy(row => (Table: row[0]!, Number: row[1]!)))
        {
            // Without them, it goes to the primary key.
            List<string> from = [.. key.Select((row, i) => row[3] ?? (i < primary.Count ? primary[i] : ""))];
            links.Add(new(new(item.Schema, key.Key.Table, ObjectKind.Table), from, [.. key.Select(row => row[2]!)])
            {
                IsReferring = true,
                Collations = [.. key.Select((row, i) => collations.GetValueOrDefault(from[i]) is { } way && way != row[4] ? Dialect.Quote(way) : "")],
            });
        }
        return links;
    }

    private string ConditionOf(string index)
    {
        var where = SqlParts.Pieces(index, Dialect.Syntax).FindLast(piece => piece.Is("where"));
        return where.Text == null ? "" : index[(where.Start + where.Text.Length)..].Trim();
    }

    /// <summary>SQLite only keeps them in the text of the table.</summary>
    private IEnumerable<TableConstraint> Checks(string sql, TableInfo table)
    {
        foreach (var item in SqlParts.Items(sql, Dialect.Syntax))
        {
            var pieces = SqlParts.Pieces(item, Dialect.Syntax);
            for (var i = 0; i + 1 < pieces.Count; i++)
            {
                if (!pieces[i].Is("check") || !pieces[i + 1].Text.StartsWith('(')) continue;
                var name = i >= 2 && pieces[i - 2].Is("constraint") ? SqlParts.Name(pieces[i - 1].Text) : "";
                var text = pieces[i + 1].Text;
                yield return new(name, ConstraintKind.Check, [.. table.Columns.Select(column => column.Name).Where(column => SqlParts.Mentions(text, column, Dialect.Syntax))], $"CHECK {text}");
            }
        }
    }

    public override async Task<IReadOnlyList<DefinitionPart>> DefineAsync(SchemaObject item, CancellationToken cancel = default)
    {
        var rows = await ListAsync($"SELECT type, sql FROM {List(item.Schema)} WHERE (name = @p0 COLLATE NOCASE AND type IN ('table', 'view')) OR (tbl_name = @p0 COLLATE NOCASE AND type IN ('index', 'trigger')) ORDER BY type = 'trigger', type = 'index', name", [item.Name], cancel);
        return [.. rows.Where(row => row[1] != null).Select(row => new DefinitionPart(row[0] switch { "index" => DefinitionKind.Index, "trigger" => DefinitionKind.Trigger, _ => DefinitionKind.Object }, row[1]!))];
    }
}
