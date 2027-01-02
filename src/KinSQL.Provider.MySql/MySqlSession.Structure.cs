using System.Globalization;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Sql;
using KinSQL.Core.Structure;

namespace KinSQL.Provider.MySql;

internal sealed partial class MySqlSession
{
    private string NameOf(SchemaObject item) => $"{Dialect.Quote(item.Schema)}.{Dialect.Quote(item.Name)}";
    private static long? Number(string? text) => long.TryParse(text, CultureInfo.InvariantCulture, out var number) ? number : null;

    private async Task<string> CreateTextAsync(SchemaObject item, CancellationToken cancel) =>
        await ListAsync($"SHOW CREATE {(item.Kind == ObjectKind.View ? "VIEW" : "TABLE")} {NameOf(item)}", [], cancel) is [[_, { } sql, ..]] ? sql : "";

    public override async Task<TableDetails> InspectAsync(SchemaObject item, CancellationToken cancel = default)
    {
        string[] name = [item.Schema, item.Name];
        var table = await DescribeAsync(item.Schema, item.Name, cancel);
        var comment = await ListAsync("SELECT TABLE_COMMENT FROM information_schema.TABLES WHERE TABLE_SCHEMA = @p0 AND TABLE_NAME = @p1", name, cancel);
        // Only the last versions can say which views use a table, so their texts are read.
        var views = await ListAsync("SELECT TABLE_NAME, VIEW_DEFINITION FROM information_schema.VIEWS WHERE TABLE_SCHEMA = @p0", [item.Schema], cancel);
        List<SchemaObject> dependents = [.. views.Where(row => row[0] != item.Name && row[1]!.Contains($"{NameOf(item)}", StringComparison.OrdinalIgnoreCase)).Select(row => new SchemaObject(item.Schema, row[0]!, ObjectKind.View))];
        if (item.Kind == ObjectKind.View)
        {
            var text = views.FirstOrDefault(row => row[0] == item.Name)?[1] ?? "";
            var known = await ListObjectsAsync(item.Schema, cancel);
            return new(table.Columns) { Dependents = dependents, DependsOn = [.. known.Where(o => o.Name != item.Name && text.Contains(NameOf(o), StringComparison.OrdinalIgnoreCase))] };
        }

        var items = SqlParts.Items(await CreateTextAsync(item, cancel), Dialect.Syntax);
        var columns = new Dictionary<string, string>();
        var constraints = new List<TableConstraint>();
        foreach (var part in items)
        {
            var pieces = SqlParts.Pieces(part, Dialect.Syntax);
            if (pieces.Count < 2) continue;
            if (pieces[0].Kind == TokenKind.QuotedName) columns[SqlParts.Name(pieces[0].Text)] = part[pieces[1].Start..];
            else if (Constraint(part, pieces, item.Schema) is { } constraint) constraints.Add(constraint);
        }
        // They have an expression only in MySQL 8.
        var parts = await ListAsync($"SHOW INDEX FROM {NameOf(item)}", [], cancel);
        var sizes = (await ListIfAllowedAsync("SELECT index_name, stat_value * @@innodb_page_size FROM mysql.innodb_index_stats WHERE database_name = @p0 AND table_name = @p1 AND stat_name = 'size'", name, cancel)).ToDictionary(row => row[0]!, row => Number(row[1]?.Split('.')[0]));
        var reads = (await ListIfAllowedAsync("SELECT INDEX_NAME, COUNT_READ FROM performance_schema.table_io_waits_summary_by_index_usage WHERE OBJECT_SCHEMA = @p0 AND OBJECT_NAME = @p1 AND INDEX_NAME IS NOT NULL AND (SELECT @@performance_schema) = 1", name, cancel)).ToDictionary(row => row[0]!, row => Number(row[1]));
        var references = await ListAsync("SELECT DISTINCT TABLE_SCHEMA, TABLE_NAME FROM information_schema.KEY_COLUMN_USAGE WHERE REFERENCED_TABLE_SCHEMA = @p0 AND REFERENCED_TABLE_NAME = @p1 AND NOT (TABLE_SCHEMA = @p0 AND TABLE_NAME = @p1)", name, cancel);
        return new([.. table.Columns.Select(column => columns.TryGetValue(column.Name, out var source)
            ? column with { Source = source, Default = MySqlTableWriter.DefaultOf(MySqlTableWriter.Clauses(source)) } : column)])
        {
            Comment = comment is [[{ } text2]] ? text2 : "",
            Indexes = [.. parts.GroupBy(row => row[2]!).Select(index => new TableIndex(index.Key,
                [.. index.Select(row => new IndexPart(row[4] is { } column ? column + (row[7] != null ? $"({row[7]})" : "") : row.Length > 14 ? row[14] ?? "?" : "?", row[4] == null || row[7] != null, row[5] == "D"))],
                index.First()[10] ?? "", index.Key == "PRIMARY", index.First()[1] == "0", sizes.GetValueOrDefault(index.Key), reads.TryGetValue(index.Key, out var count) ? count : null))],
            Constraints = constraints,
            Dependents = dependents,
            ReferencedBy = references.ConvertAll(row => new SchemaObject(row[0]!, row[1]!, ObjectKind.Table)),
        };
    }

    public override async Task<IReadOnlyList<RowLink>> ListReferringAsync(SchemaObject item, CancellationToken cancel = default)
    {
        // MariaDB hides REFERENTIAL_CONSTRAINTS from an account that can only read.
        var rows = await ListAsync("""
            SELECT CONSTRAINT_NAME, TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, REFERENCED_COLUMN_NAME, REFERENCED_TABLE_SCHEMA, REFERENCED_TABLE_NAME, @@lower_case_table_names
            FROM information_schema.KEY_COLUMN_USAGE WHERE REFERENCED_TABLE_SCHEMA = @p0 AND REFERENCED_TABLE_NAME = @p1 ORDER BY TABLE_SCHEMA, TABLE_NAME, CONSTRAINT_NAME, ORDINAL_POSITION
            """, [item.Schema, item.Name], cancel);
        // The list does not look at the accents nor at the capitals, and for some servers the capitals also make another table.
        var capitals = rows is [[.., "0"], ..] ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var own = rows.Where(row => row[5]!.Equals(item.Schema, capitals) && row[6]!.Equals(item.Name, capitals));
        return [.. own.GroupBy(row => (Schema: row[1]!, Table: row[2]!, Name: row[0]!)).Select(key =>
            new RowLink(new(key.Key.Schema, key.Key.Table, ObjectKind.Table), [.. key.Select(row => row[4]!)], [.. key.Select(row => row[3]!)]) { Name = key.Key.Name, IsReferring = true })];
    }

    /// <summary>Reads a line like CONSTRAINT `a` FOREIGN KEY (`b`) REFERENCES `c` (`d`) ON DELETE CASCADE.</summary>
    private TableConstraint? Constraint(string text, List<SqlPiece> pieces, string schema)
    {
        var (name, at) = ("", 0);
        if (pieces[0].Is("constraint")) (name, at) = pieces[1].Kind == TokenKind.QuotedName ? (SqlParts.Name(pieces[1].Text), 2) : ("", 1);
        var definition = text[pieces[at].Start..];
        List<string> Columns(int from) => pieces.Skip(from).FirstOrDefault(piece => piece.Text.StartsWith('(')).Text is { } list ? SqlParts.Names(list, Dialect.Syntax) : [];
        if (pieces[at].Is("primary")) return new("PRIMARY", ConstraintKind.Primary, Columns(at), definition);
        if (pieces[at].Is("unique")) return new(pieces.Skip(at).FirstOrDefault(piece => piece.Kind == TokenKind.QuotedName).Text is { } key ? SqlParts.Name(key) : name, ConstraintKind.Unique, Columns(at), definition);
        if (pieces[at].Is("check"))
            return new(name, ConstraintKind.Check, SqlParts.Pieces(definition, Dialect.Syntax) is [_, { } condition, ..] ? Mentioned(condition.Text) : [], definition);
        if (!pieces[at].Is("foreign")) return null;
        var to = pieces.FindIndex(at, piece => piece.Is("references"));
        var target = pieces[to + 1];
        var next = to + 2;
        // A key to another database has both names.
        if (pieces[next] is { Kind: TokenKind.Symbol, Text: "." }) (schema, target, next) = (SqlParts.Name(target.Text), pieces[next + 1], next + 2);
        string Action(string word)
        {
            var on = pieces.FindIndex(next, piece => piece.Is("on"));
            while (on >= 0 && !pieces[on + 1].Is(word)) on = pieces.FindIndex(on + 1, piece => piece.Is("on"));
            return on < 0 ? "NO ACTION" : (pieces[on + 2].Is("set") || pieces[on + 2].Is("no") ? $"{pieces[on + 2].Text} {pieces[on + 3].Text}" : pieces[on + 2].Text).ToUpperInvariant();
        }
        return new(name, ConstraintKind.Foreign, Columns(at), definition, new(schema, SqlParts.Name(target.Text), Columns(next), Action("update"), Action("delete")));
    }

    private List<string> Mentioned(string condition) => [.. SqlParts.Pieces(condition[1..^1], Dialect.Syntax).SelectMany(piece => piece.Text.StartsWith('(') ? Mentioned(piece.Text) : piece.Kind == TokenKind.QuotedName ? [SqlParts.Name(piece.Text)] : []).Distinct()];

    public override async Task<IReadOnlyList<DefinitionPart>> DefineAsync(SchemaObject item, CancellationToken cancel = default)
    {
        var text = await CreateTextAsync(item, cancel);
        if (item.Kind == ObjectKind.View)
        {
            if (text.StartsWith("CREATE ", StringComparison.Ordinal)) text = "CREATE OR REPLACE" + text[6..];
            return [new(DefinitionKind.Object, SqlFormatter.Format(text, Dialect, 2, WordCase.Upper))];
        }
        var parts = new List<DefinitionPart> { new(DefinitionKind.Object, text) };
        var triggers = await ListAsync("SELECT TRIGGER_NAME, ACTION_TIMING, EVENT_MANIPULATION, ACTION_STATEMENT FROM information_schema.TRIGGERS WHERE EVENT_OBJECT_SCHEMA = @p0 AND EVENT_OBJECT_TABLE = @p1 ORDER BY EVENT_MANIPULATION, ACTION_TIMING, ACTION_ORDER", [item.Schema, item.Name], cancel);
        parts.AddRange(triggers.Select(row => new DefinitionPart(DefinitionKind.Trigger, $"CREATE TRIGGER {Dialect.Write(row[0]!)} {row[1]} {row[2]} ON {Dialect.Write(item.Schema)}.{Dialect.Write(item.Name)} FOR EACH ROW {row[3]}")));
        parts.AddRange((await ListGrantsAsync(item, cancel)).Where(grant => grant.Scope == GrantScope.Object)
            .Select(grant => new DefinitionPart(DefinitionKind.Grant, $"GRANT {string.Join(", ", grant.Privileges)} ON {Dialect.Write(item.Schema)}.{Dialect.Write(item.Name)} TO {grant.Grantee}{(grant.CanGrant ? " WITH GRANT OPTION" : "")}")));
        return parts;
    }

    public override async Task<IReadOnlyList<Grant>> ListGrantsAsync(SchemaObject item, CancellationToken cancel = default)
    {
        // Each account sees at least its own ones. The name of a database can be a pattern, where _ is any letter.
        var rows = await ListAsync("""
            SELECT 'o', GRANTEE, PRIVILEGE_TYPE, IS_GRANTABLE FROM information_schema.TABLE_PRIVILEGES WHERE TABLE_SCHEMA = @p0 AND TABLE_NAME = @p1
            UNION ALL SELECT 's', GRANTEE, PRIVILEGE_TYPE, IS_GRANTABLE FROM information_schema.SCHEMA_PRIVILEGES WHERE @p0 LIKE TABLE_SCHEMA
            UNION ALL SELECT 'g', GRANTEE, PRIVILEGE_TYPE, IS_GRANTABLE FROM information_schema.USER_PRIVILEGES
            WHERE PRIVILEGE_TYPE IN ('SELECT', 'INSERT', 'UPDATE', 'DELETE', 'CREATE', 'DROP', 'ALTER', 'INDEX', 'REFERENCES', 'TRIGGER', 'CREATE VIEW', 'SHOW VIEW')
            """, [item.Schema, item.Name], cancel);
        return [.. rows.GroupBy(row => (row[0], row[1], row[3])).OrderBy(group => "osg".IndexOf(group.Key.Item1![0])).ThenBy(group => group.Key.Item2, StringComparer.Ordinal).Select(group =>
            new Grant(group.Key.Item2!, [.. group.Select(row => row[2]!)], group.Key.Item1 switch { "o" => GrantScope.Object, "s" => GrantScope.Schema, _ => GrantScope.Server }, group.Key.Item3 == "YES"))];
    }
}
