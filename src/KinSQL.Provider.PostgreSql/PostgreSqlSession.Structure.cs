using System.Globalization;
using System.Text;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Structure;

namespace KinSQL.Provider.PostgreSql;

internal sealed partial class PostgreSqlSession
{
    // A list of names in one value.
    private const char Unit = '\u001f';

    private const string FromTable = "FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace";
    private const string OfTable = "n.nspname = @p0 AND c.relname = @p1";

    private static string[] Split(string? list) => string.IsNullOrEmpty(list) ? [] : list.Split(Unit);
    private static long? Number(string? text) => long.TryParse(text, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static string Action(string? letter) => letter switch { "r" => "RESTRICT", "c" => "CASCADE", "n" => "SET NULL", "d" => "SET DEFAULT", _ => "NO ACTION" };

    public override async Task<TableDetails> InspectAsync(SchemaObject item, CancellationToken cancel = default)
    {
        string[] name = [item.Schema, item.Name];
        var table = await DescribeAsync(item.Schema, item.Name, cancel);
        var about = await ListAsync($"SELECT pg_catalog.obj_description(c.oid, 'pg_class'), c.relkind {FromTable} WHERE {OfTable}", name, cancel);
        var indexes = await ListAsync($"""
            SELECT i.relname, m.amname, x.indisprimary, x.indisunique, pg_catalog.pg_relation_size(i.oid), s.idx_scan, pg_catalog.pg_get_expr(x.indpred, x.indrelid), x.indisvalid,
              EXISTS (SELECT 1 FROM pg_catalog.pg_constraint k WHERE k.conindid = i.oid AND k.contype IN ('p', 'u', 'x')),
              (SELECT string_agg(CASE WHEN x.indkey[p - 1] = 0 THEN 'e' ELSE 'c' END || CASE WHEN pg_catalog.pg_index_column_has_property(i.oid, p, 'desc') THEN 'd' ELSE 'a' END
                || COALESCE((SELECT a.attname FROM pg_catalog.pg_attribute a WHERE a.attrelid = c.oid AND a.attnum = x.indkey[p - 1] AND a.attnum <> 0), pg_catalog.pg_get_indexdef(i.oid, p, true)), chr(31) ORDER BY p)
                FROM generate_series(1, x.indnkeyatts) p)
            {FromTable} JOIN pg_catalog.pg_index x ON x.indrelid = c.oid JOIN pg_catalog.pg_class i ON i.oid = x.indexrelid JOIN pg_catalog.pg_am m ON m.oid = i.relam
            LEFT JOIN pg_catalog.pg_stat_all_indexes s ON s.indexrelid = i.oid WHERE {OfTable} ORDER BY NOT x.indisprimary, i.relname
            """, name, cancel);
        // Since version 18, NOT NULL is also there. A key to a table with partitions has a copy for each one of them.
        var constraints = await ListAsync($"""
            SELECT k.conname, k.contype, pg_catalog.pg_get_constraintdef(k.oid, true), k.convalidated, fn.nspname, f.relname, k.confupdtype, k.confdeltype,
              (SELECT string_agg(a.attname, chr(31) ORDER BY o.at) FROM unnest(k.conkey) WITH ORDINALITY o(num, at) JOIN pg_catalog.pg_attribute a ON a.attrelid = k.conrelid AND a.attnum = o.num),
              (SELECT string_agg(a.attname, chr(31) ORDER BY o.at) FROM unnest(k.confkey) WITH ORDINALITY o(num, at) JOIN pg_catalog.pg_attribute a ON a.attrelid = k.confrelid AND a.attnum = o.num)
            {FromTable} JOIN pg_catalog.pg_constraint k ON k.conrelid = c.oid
            LEFT JOIN pg_catalog.pg_class f ON f.oid = k.confrelid LEFT JOIN pg_catalog.pg_namespace fn ON fn.oid = f.relnamespace
            WHERE {OfTable} AND k.contype IN ('p', 'u', 'f', 'c', 'x') AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint p WHERE p.oid = k.conparentid AND p.conrelid = k.conrelid)
            ORDER BY k.contype <> 'p', k.contype <> 'u', k.contype <> 'f', k.conname
            """, name, cancel);
        // A view is a rule over the tables that it reads.
        var views = await ListAsync($"""
            SELECT DISTINCT vn.nspname, v.relname {FromTable} JOIN pg_catalog.pg_depend d ON d.refobjid = c.oid AND d.refclassid = 'pg_catalog.pg_class'::regclass AND d.classid = 'pg_catalog.pg_rewrite'::regclass
            JOIN pg_catalog.pg_rewrite r ON r.oid = d.objid JOIN pg_catalog.pg_class v ON v.oid = r.ev_class AND v.oid <> c.oid AND v.relkind IN ('v', 'm')
            JOIN pg_catalog.pg_namespace vn ON vn.oid = v.relnamespace WHERE {OfTable} ORDER BY 1, 2
            """, name, cancel);
        var reads = item.Kind != ObjectKind.View ? [] : await ListAsync($"""
            SELECT DISTINCT tn.nspname, t.relname, t.relkind IN ('v', 'm') {FromTable} JOIN pg_catalog.pg_rewrite r ON r.ev_class = c.oid
            JOIN pg_catalog.pg_depend d ON d.objid = r.oid AND d.classid = 'pg_catalog.pg_rewrite'::regclass AND d.refclassid = 'pg_catalog.pg_class'::regclass
            JOIN pg_catalog.pg_class t ON t.oid = d.refobjid AND t.oid <> c.oid AND t.relkind IN ('r', 'p', 'v', 'm', 'f') JOIN pg_catalog.pg_namespace tn ON tn.oid = t.relnamespace
            WHERE {OfTable} ORDER BY 1, 2
            """, name, cancel);
        var references = await ListAsync($"""
            SELECT DISTINCT tn.nspname, t.relname {FromTable} JOIN pg_catalog.pg_constraint k ON k.confrelid = c.oid AND k.contype = 'f'
            JOIN pg_catalog.pg_class t ON t.oid = k.conrelid AND t.oid <> c.oid JOIN pg_catalog.pg_namespace tn ON tn.oid = t.relnamespace WHERE {OfTable} ORDER BY 1, 2
            """, name, cancel);
        var since = await ListAsync("SELECT to_char(stats_reset, 'YYYY-MM-DD') FROM pg_catalog.pg_stat_database WHERE datname = current_database()", [], cancel);
        return new(table.Columns)
        {
            Comment = about is [[{ } comment, _]] ? comment : "",
            IsMaterialized = about is [[_, "m"]],
            Indexes = indexes.ConvertAll(row => new TableIndex(row[0]!, [.. Split(row[9]).Select(part => new IndexPart(part[2..], part[0] == 'e', part[1] == 'd'))], row[1]!, row[2] == "t", row[3] == "t",
                Number(row[4]), Number(row[5]), row[6] ?? "", row[8] == "t", row[7] == "t")),
            Constraints = constraints.ConvertAll(row => new TableConstraint(row[0]!,
                row[1] switch { "p" => ConstraintKind.Primary, "u" => ConstraintKind.Unique, "f" => ConstraintKind.Foreign, "c" => ConstraintKind.Check, _ => ConstraintKind.Other },
                Split(row[8]), row[2]!, row[1] == "f" ? new(row[4]!, row[5]!, Split(row[9]), Action(row[6]), Action(row[7])) : null, row[3] == "t")),
            Dependents = views.ConvertAll(row => new SchemaObject(row[0]!, row[1]!, ObjectKind.View)),
            DependsOn = reads.ConvertAll(row => new SchemaObject(row[0]!, row[1]!, row[2] == "t" ? ObjectKind.View : ObjectKind.Table)),
            ReferencedBy = references.ConvertAll(row => new SchemaObject(row[0]!, row[1]!, ObjectKind.Table)),
            CountedSince = since is [[{ } day]] ? day : "",
        };
    }

    public override async Task<IReadOnlyList<RowLink>> ListReferringAsync(SchemaObject item, CancellationToken cancel = default)
    {
        // The partitions have a copy of the key of their table. The texts are compared like in the table that is referred to, and that
        // is only another way if one of the two can take different texts as the same.
        var rows = await ListAsync($"""
            SELECT k.conname, tn.nspname, t.relname,
              (SELECT string_agg(a.attname, chr(31) ORDER BY o.at) FROM unnest(k.confkey) WITH ORDINALITY o(num, at) JOIN pg_catalog.pg_attribute a ON a.attrelid = k.confrelid AND a.attnum = o.num),
              (SELECT string_agg(a.attname, chr(31) ORDER BY o.at) FROM unnest(k.conkey) WITH ORDINALITY o(num, at) JOIN pg_catalog.pg_attribute a ON a.attrelid = k.conrelid AND a.attnum = o.num),
              (SELECT string_agg(CASE WHEN a.attcollation <> b.attcollation AND NOT (l.collisdeterministic AND m.collisdeterministic) THEN quote_ident(ln.nspname) || '.' || quote_ident(l.collname) ELSE '' END, chr(31) ORDER BY o.at)
                FROM unnest(k.confkey, k.conkey) WITH ORDINALITY o(num, own, at) JOIN pg_catalog.pg_attribute a ON a.attrelid = k.confrelid AND a.attnum = o.num
                JOIN pg_catalog.pg_attribute b ON b.attrelid = k.conrelid AND b.attnum = o.own LEFT JOIN pg_catalog.pg_collation l ON l.oid = a.attcollation
                LEFT JOIN pg_catalog.pg_collation m ON m.oid = b.attcollation LEFT JOIN pg_catalog.pg_namespace ln ON ln.oid = l.collnamespace),
              pg_catalog.pg_get_constraintdef(k.oid) LIKE '%, PERIOD %'
            {FromTable} JOIN pg_catalog.pg_constraint k ON k.confrelid = c.oid AND k.contype = 'f' JOIN pg_catalog.pg_class t ON t.oid = k.conrelid JOIN pg_catalog.pg_namespace tn ON tn.oid = t.relnamespace
            WHERE {OfTable} AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint p WHERE p.oid = k.conparentid AND p.confrelid = k.confrelid) ORDER BY tn.nspname, t.relname, k.conname
            """, [item.Schema, item.Name], cancel);
        return rows.ConvertAll(row => new RowLink(new(row[1]!, row[2]!, ObjectKind.Table), Split(row[3]), Split(row[4])) { Name = row[0]!, IsReferring = true, Collations = Split(row[5]), IsOfPeriod = row[6] == "t" });
    }

    public override async Task<IReadOnlyList<DefinitionPart>> DefineAsync(SchemaObject item, CancellationToken cancel = default)
    {
        string[] name = [item.Schema, item.Name];
        var full = $"{Dialect.Write(item.Schema)}.{Dialect.Write(item.Name)}";
        var parts = new List<DefinitionPart>();
        var about = await ListAsync($"""
            SELECT c.relkind, CASE WHEN c.relkind IN ('v', 'm') THEN pg_catalog.pg_get_viewdef(c.oid, true) END, c.relpersistence = 'u', array_to_string(c.reloptions, ', '),
              CASE WHEN c.relkind = 'p' THEN pg_catalog.pg_get_partkeydef(c.oid) END, pg_catalog.pg_get_expr(c.relpartbound, c.oid), pg_catalog.obj_description(c.oid, 'pg_class'),
              (SELECT string_agg(i.inhparent::regclass::text, ', ' ORDER BY i.inhseqno) FROM pg_catalog.pg_inherits i WHERE i.inhrelid = c.oid),
              (SELECT quote_ident(s.srvname) || COALESCE(' OPTIONS (' || (SELECT string_agg(quote_ident(split_part(o, '=', 1)) || ' ' || quote_literal(substr(o, strpos(o, '=') + 1)), ', ') FROM unnest(f.ftoptions) o) || ')', '')
                FROM pg_catalog.pg_foreign_table f JOIN pg_catalog.pg_foreign_server s ON s.oid = f.ftserver WHERE f.ftrelid = c.oid)
            {FromTable} WHERE {OfTable}
            """, name, cancel);
        if (about is not [[{ } kind, var view, var isUnlogged, var options, var partition, var bound, var comment, var parents, var server]]) return [];
        var with = string.IsNullOrEmpty(options) ? "" : $" WITH ({options})";
        if (view != null) parts.Add(new(DefinitionKind.Object, $"CREATE {(kind == "m" ? "MATERIALIZED VIEW" : "OR REPLACE VIEW")} {full}{with} AS\n{view.Trim().TrimEnd(';')}"));
        else
        {
            var columns = await ListAsync($"""
                SELECT quote_ident(a.attname), pg_catalog.format_type(a.atttypid, a.atttypmod), CASE WHEN a.attcollation <> t.typcollation THEN (SELECT quote_ident(l.collname) FROM pg_catalog.pg_collation l WHERE l.oid = a.attcollation) END,
                  a.attidentity, a.attgenerated, pg_catalog.pg_get_expr(d.adbin, d.adrelid), a.attnotnull, a.attislocal
                {FromTable} JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped JOIN pg_catalog.pg_type t ON t.oid = a.atttypid
                LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid = c.oid AND d.adnum = a.attnum WHERE {OfTable} ORDER BY a.attnum
                """, name, cancel);
            // The numbers of a serial column come from here.
            var sequences = await ListAsync($"""
                SELECT s.oid::regclass::text, a.attname FROM pg_catalog.pg_depend d JOIN pg_catalog.pg_class s ON s.oid = d.objid AND s.relkind = 'S' JOIN pg_catalog.pg_class c ON c.oid = d.refobjid
                JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid AND a.attnum = d.refobjsubid AND a.attidentity = ''
                WHERE d.classid = 'pg_catalog.pg_class'::regclass AND d.refclassid = 'pg_catalog.pg_class'::regclass AND d.deptype = 'a' AND {OfTable} ORDER BY 1
                """, name, cancel);
            var constraints = await ListAsync($"""
                SELECT quote_ident(k.conname), pg_catalog.pg_get_constraintdef(k.oid, false) {FromTable} JOIN pg_catalog.pg_constraint k ON k.conrelid = c.oid
                WHERE {OfTable} AND k.contype IN ('p', 'u', 'f', 'c', 'x') AND k.conislocal ORDER BY k.contype <> 'p', k.contype <> 'u', k.contype <> 'f', k.conname
                """, name, cancel);
            foreach (var row in sequences) parts.Add(new(DefinitionKind.Object, $"CREATE SEQUENCE IF NOT EXISTS {row[0]}"));
            var shown = columns.Where(row => bound == null && row[7] == "t").ToList();
            var (names, types) = (shown.Select(row => row[0]!.Length).DefaultIfEmpty().Max(), shown.Select(row => row[1]!.Length).DefaultIfEmpty().Max());
            var body = shown.Select(row => $"{row[0]!.PadRight(names)}  {row[1]!.PadRight(types)}{(row[2] != null ? $" COLLATE {row[2]}" : "")}"
                + row[3] switch { "a" => " GENERATED ALWAYS AS IDENTITY", "d" => " GENERATED BY DEFAULT AS IDENTITY", _ => "" }
                + (row[4] is "s" or "v" ? $" GENERATED ALWAYS AS ({row[5]}){(row[4] == "s" ? " STORED" : "")}" : "")
                + (row[6] == "t" ? " NOT NULL" : "") + (row[4] is not ("s" or "v") && row[5] != null ? $" DEFAULT {row[5]}" : "")).Select(line => line.TrimEnd())
                .Concat(constraints.Select(row => $"CONSTRAINT {row[0]} {row[1]}")).ToList();
            var text = new StringBuilder($"CREATE {(isUnlogged == "t" ? "UNLOGGED " : "")}{(kind == "f" ? "FOREIGN " : "")}TABLE {full}");
            if (bound != null) text.Append($" PARTITION OF {parents}");
            if (body.Count > 0 || bound == null) text.Append($" (\n  {string.Join(",\n  ", body)}\n)");
            if (bound != null) text.Append($" {bound}");
            else if (parents != null) text.Append($" INHERITS ({parents})");
            if (partition != null) text.Append($" PARTITION BY {partition}");
            if (server != null) text.Append($" SERVER {server}");
            parts.Add(new(DefinitionKind.Object, text.Append(with).ToString()));
            foreach (var row in sequences) parts.Add(new(DefinitionKind.Object, $"ALTER SEQUENCE {row[0]} OWNED BY {full}.{Dialect.Write(row[1]!)}"));
        }
        // The ones of the constraints are made with them.
        var indexes = await ListAsync($"""
            SELECT pg_catalog.pg_get_indexdef(x.indexrelid) {FromTable} JOIN pg_catalog.pg_index x ON x.indrelid = c.oid JOIN pg_catalog.pg_class i ON i.oid = x.indexrelid
            WHERE {OfTable} AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint k WHERE k.conindid = x.indexrelid AND k.contype IN ('p', 'u', 'x')) ORDER BY i.relname
            """, name, cancel);
        parts.AddRange(indexes.Select(row => new DefinitionPart(DefinitionKind.Index, row[0]!)));
        var triggers = await ListAsync($"SELECT pg_catalog.pg_get_triggerdef(t.oid) {FromTable} JOIN pg_catalog.pg_trigger t ON t.tgrelid = c.oid AND NOT t.tgisinternal WHERE {OfTable} ORDER BY t.tgname", name, cancel);
        parts.AddRange(triggers.Select(row => new DefinitionPart(DefinitionKind.Trigger, row[0]!)));
        if (comment != null) parts.Add(new(DefinitionKind.Comment, $"COMMENT ON {kind switch { "v" => "VIEW", "m" => "MATERIALIZED VIEW", "f" => "FOREIGN TABLE", _ => "TABLE" }} {full} IS {Dialect.Literal(comment, false, "text")}"));
        var comments = await ListAsync($"SELECT quote_ident(a.attname), d.description {FromTable} JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 JOIN pg_catalog.pg_description d ON d.objoid = c.oid AND d.classoid = 'pg_catalog.pg_class'::regclass AND d.objsubid = a.attnum WHERE {OfTable} ORDER BY a.attnum", name, cancel);
        parts.AddRange(comments.Select(row => new DefinitionPart(DefinitionKind.Comment, $"COMMENT ON COLUMN {full}.{row[0]} IS {Dialect.Literal(row[1]!, false, "text")}")));
        foreach (var grant in await ListGrantsAsync(item, cancel))
            parts.Add(new(DefinitionKind.Grant, $"GRANT {string.Join(", ", grant.Privileges)} ON {full} TO {(grant.Grantee == "PUBLIC" ? "PUBLIC" : Dialect.Write(grant.Grantee))}{(grant.CanGrant ? " WITH GRANT OPTION" : "")}"));
        return parts;
    }

    public override async Task<IReadOnlyList<Grant>> ListGrantsAsync(SchemaObject item, CancellationToken cancel = default)
    {
        // The owner can always do everything, also if nothing says so.
        var rows = await ListAsync($"""
            SELECT COALESCE(r.rolname, 'PUBLIC'), g.is_grantable, string_agg(g.privilege_type, chr(31) ORDER BY g.privilege_type)
            {FromTable} CROSS JOIN LATERAL pg_catalog.aclexplode(COALESCE(c.relacl, pg_catalog.acldefault('r', c.relowner))) g LEFT JOIN pg_catalog.pg_roles r ON r.oid = g.grantee
            WHERE {OfTable} GROUP BY 1, 2, r.oid = c.relowner ORDER BY r.oid = c.relowner DESC NULLS LAST, 1
            """, [item.Schema, item.Name], cancel);
        return rows.ConvertAll(row => new Grant(row[0]!, Split(row[2]), GrantScope.Object, row[1] == "t"));
    }
}
