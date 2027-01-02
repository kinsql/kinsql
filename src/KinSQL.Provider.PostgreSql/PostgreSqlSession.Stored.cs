using System.Globalization;
using KinSQL.Core.Connections;

namespace KinSQL.Provider.PostgreSql;

internal sealed partial class PostgreSqlSession
{
    private const string FromRoutine = "FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace";

    /// <summary>What an extension brings, or what the server makes with a type, was not written by anybody here. Some extensions have hundreds.</summary>
    private const string OwnRoutine = "NOT EXISTS (SELECT 1 FROM pg_catalog.pg_depend e WHERE e.classid = 'pg_catalog.pg_proc'::regclass AND e.objid = p.oid AND e.deptype IN ('e', 'i'))";

    // The ones that the server makes in each partition for the trigger of the whole table are not apart. In version 12 they are internal, and this column does not exist.
    private const string OwnTrigger = "NOT t.tgisinternal AND (NOT c.relispartition OR COALESCE(pg_catalog.to_jsonb(t) ->> 'tgparentid', '0') = '0')";

    public override IReadOnlyList<StoredKind> StoredKinds => [StoredKind.Function, StoredKind.Procedure, StoredKind.Trigger, StoredKind.Sequence];

    private static StoredKind RoutineKind(string? letter) => letter switch { "p" => StoredKind.Procedure, "a" => StoredKind.Aggregate, "w" => StoredKind.WindowFunction, _ => StoredKind.Function };

    private static string LetterOf(StoredKind kind) => kind switch { StoredKind.Procedure => "p", StoredKind.Aggregate => "a", StoredKind.WindowFunction => "w", _ => "f" };

    protected override async Task<IReadOnlyList<StoredObject>> ReadStoredAsync(string schema, StoredKind kind, CancellationToken cancel)
    {
        switch (kind)
        {
            case StoredKind.Trigger:
                var triggers = await ListAsync($"SELECT t.tgname, c.relname {FromTable} JOIN pg_catalog.pg_trigger t ON t.tgrelid = c.oid WHERE n.nspname = @p0 AND {OwnTrigger} ORDER BY t.tgname, c.relname", [schema], cancel);
                return triggers.ConvertAll(row => new StoredObject(schema, row[0]!, kind, Table: row[1]!));
            case StoredKind.Sequence:
                var sequences = await ListAsync($"SELECT c.relname {FromTable} WHERE n.nspname = @p0 AND c.relkind = 'S' ORDER BY c.relname", [schema], cancel);
                return sequences.ConvertAll(row => new StoredObject(schema, row[0]!, kind));
            default:
                var routines = await ListAsync($"""
                    SELECT p.proname, p.prokind, pg_catalog.oidvectortypes(p.proargtypes) {FromRoutine}
                    WHERE n.nspname = @p0 AND p.prokind IN ({(kind == StoredKind.Procedure ? "'p'" : "'f', 'a', 'w'")}) AND {OwnRoutine} ORDER BY 1, 3
                    """, [schema], cancel);
                return routines.ConvertAll(row => new StoredObject(schema, row[0]!, RoutineKind(row[1]), row[2]!));
        }
    }

    protected override Task<StoredDetails?> ReadStoredAsync(StoredObject item, CancellationToken cancel) => item.Kind switch
    {
        StoredKind.Trigger => InspectTriggerAsync(item, cancel),
        StoredKind.Sequence => InspectSequenceAsync(item, cancel),
        StoredKind.Event => throw new NotSupportedException($"{ServerVersion} has no {item.Kind}"),
        _ => InspectRoutineAsync(item, cancel),
    };

    private async Task<StoredDetails?> InspectRoutineAsync(StoredObject item, CancellationToken cancel)
    {
        var rows = await ListAsync($"""
            SELECT p.oid, CASE WHEN p.prokind <> 'a' THEN pg_catalog.pg_get_functiondef(p.oid) END, pg_catalog.pg_get_function_arguments(p.oid), pg_catalog.pg_get_function_result(p.oid), l.lanname,
              CASE p.provolatile WHEN 'i' THEN 'IMMUTABLE' WHEN 's' THEN 'STABLE' ELSE 'VOLATILE' END, CASE WHEN p.prosecdef THEN 'DEFINER' ELSE 'INVOKER' END,
              pg_catalog.pg_get_userbyid(p.proowner), pg_catalog.obj_description(p.oid, 'pg_proc')
            {FromRoutine} JOIN pg_catalog.pg_language l ON l.oid = p.prolang
            WHERE n.nspname = @p0 AND p.proname = @p1 AND pg_catalog.oidvectortypes(p.proargtypes) = @p2 AND p.prokind = '{LetterOf(item.Kind)}'
            """, [item.Schema, item.Name, item.Arguments ?? ""], cancel);
        if (rows is not [[{ } id, var sql, var arguments, var result, var language, var behavior, var security, var owner, var comment]]) return null;
        var (isAggregate, isProcedure) = (item.Kind == StoredKind.Aggregate, item.Kind == StoredKind.Procedure);
        return new(isAggregate ? await AggregateTextAsync(item, id, cancel) : sql!.Trim(), Facts(
            (StoredFactKind.Arguments, arguments),
            (StoredFactKind.Returns, result),
            // The server writes them for all of them, but for an aggregate they say nothing.
            (StoredFactKind.Language, isAggregate ? null : language),
            (StoredFactKind.Behavior, isAggregate || isProcedure ? null : behavior),
            (StoredFactKind.Security, isAggregate ? null : security),
            (StoredFactKind.Owner, owner),
            (StoredFactKind.Comment, comment)));
    }

    /// <summary>The server writes the text of all the functions except these.</summary>
    private async Task<string> AggregateTextAsync(StoredObject item, string id, CancellationToken cancel)
    {
        static string Function(string column) => $"CASE WHEN a.{column} <> 0 THEN a.{column}::regproc::text END";
        static string Change(string column) => $"CASE WHEN a.{column} <> CASE WHEN a.aggkind = 'n' THEN 'r' ELSE 'w' END THEN CASE a.{column} WHEN 'r' THEN 'READ_ONLY' WHEN 's' THEN 'SHAREABLE' ELSE 'READ_WRITE' END END";
        string[] names =
        [
            "SFUNC", "STYPE", "SSPACE", "FINALFUNC", "FINALFUNC_EXTRA", "FINALFUNC_MODIFY", "COMBINEFUNC", "SERIALFUNC", "DESERIALFUNC", "INITCOND", "MSFUNC", "MINVFUNC", "MSTYPE", "MSSPACE",
            "MFINALFUNC", "MFINALFUNC_EXTRA", "MFINALFUNC_MODIFY", "MINITCOND", "SORTOP", "PARALLEL", "HYPOTHETICAL",
        ];
        // What has only its name when it is there gives an empty text.
        var rows = await ListAsync($"""
            SELECT pg_catalog.pg_get_function_identity_arguments(p.oid), {Function("aggtransfn")}, pg_catalog.format_type(a.aggtranstype, NULL), NULLIF(a.aggtransspace, 0)::text,
              {Function("aggfinalfn")}, CASE WHEN a.aggfinalextra THEN '' END, CASE WHEN a.aggfinalfn <> 0 THEN {Change("aggfinalmodify")} END,
              {Function("aggcombinefn")}, {Function("aggserialfn")}, {Function("aggdeserialfn")}, quote_literal(a.agginitval),
              {Function("aggmtransfn")}, {Function("aggminvtransfn")}, CASE WHEN a.aggmtranstype <> 0 THEN pg_catalog.format_type(a.aggmtranstype, NULL) END, NULLIF(a.aggmtransspace, 0)::text,
              {Function("aggmfinalfn")}, CASE WHEN a.aggmfinalextra THEN '' END, CASE WHEN a.aggmfinalfn <> 0 THEN {Change("aggmfinalmodify")} END, quote_literal(a.aggminitval),
              (SELECT 'OPERATOR(' || quote_ident(s.nspname) || '.' || o.oprname || ')' FROM pg_catalog.pg_operator o JOIN pg_catalog.pg_namespace s ON s.oid = o.oprnamespace WHERE o.oid = a.aggsortop),
              CASE p.proparallel WHEN 's' THEN 'SAFE' WHEN 'r' THEN 'RESTRICTED' END, CASE WHEN a.aggkind = 'h' THEN '' END
            FROM pg_catalog.pg_aggregate a JOIN pg_catalog.pg_proc p ON p.oid = a.aggfnoid WHERE p.oid = {uint.Parse(id, CultureInfo.InvariantCulture)}
            """, [], cancel);
        if (rows is not [var row]) return "";
        var parts = names.Select((name, i) => (Name: name, Value: row[i + 1])).Where(part => part.Value != null).Select(part => part.Value!.Length == 0 ? part.Name : $"{part.Name} = {part.Value}");
        return $"CREATE AGGREGATE {FullNameOf(item)}({(row[0]!.Length == 0 ? "*" : row[0])}) (\n  {string.Join(",\n  ", parts)}\n)";
    }

    private string FullNameOf(StoredObject item) => $"{Dialect.Write(item.Schema)}.{Dialect.Write(item.Name)}";

    private async Task<StoredDetails?> InspectTriggerAsync(StoredObject item, CancellationToken cancel)
    {
        var rows = await ListAsync($"""
            SELECT pg_catalog.pg_get_triggerdef(t.oid), c.relkind IN ('v', 'm'),
              CASE WHEN t.tgtype & 2 <> 0 THEN 'BEFORE' WHEN t.tgtype & 64 <> 0 THEN 'INSTEAD OF' ELSE 'AFTER' END || ' ' || concat_ws(' OR ', CASE WHEN t.tgtype & 4 <> 0 THEN 'INSERT' END,
                CASE WHEN t.tgtype & 16 <> 0 THEN 'UPDATE' END, CASE WHEN t.tgtype & 8 <> 0 THEN 'DELETE' END, CASE WHEN t.tgtype & 32 <> 0 THEN 'TRUNCATE' END)
                || CASE WHEN t.tgtype & 1 <> 0 THEN ' FOR EACH ROW' ELSE ' FOR EACH STATEMENT' END,
              CASE t.tgenabled WHEN 'O' THEN 'ENABLED' WHEN 'D' THEN 'DISABLED' WHEN 'R' THEN 'ENABLED REPLICA' ELSE 'ENABLED ALWAYS' END, pg_catalog.obj_description(t.oid, 'pg_trigger'), fn.nspname, f.proname, pg_catalog.oidvectortypes(f.proargtypes)
            {FromTable} JOIN pg_catalog.pg_trigger t ON t.tgrelid = c.oid JOIN pg_catalog.pg_proc f ON f.oid = t.tgfoid JOIN pg_catalog.pg_namespace fn ON fn.oid = f.pronamespace
            WHERE {OfTable} AND t.tgname = @p2 AND NOT t.tgisinternal
            """, [item.Schema, item.Table, item.Name], cancel);
        if (rows is not [var row]) return null;
        return new(row[0], Facts((StoredFactKind.Moment, row[2]), (StoredFactKind.State, row[3]), (StoredFactKind.Comment, row[4])))
        {
            Table = new(item.Schema, item.Table, row[1] == "t" ? ObjectKind.View : ObjectKind.Table),
            Calls = new(row[5]!, row[6]!, StoredKind.Function, row[7]!),
        };
    }

    private async Task<StoredDetails?> InspectSequenceAsync(StoredObject item, CancellationToken cancel)
    {
        // The number is asked for only if the account can see it, because without the permission the answer is the same as for one that was never used.
        var rows = await ListAsync($"""
            SELECT pg_catalog.format_type(s.seqtypid, NULL), s.seqstart, s.seqincrement, s.seqmin, s.seqmax, s.seqcache, CASE WHEN s.seqcycle THEN 'YES' ELSE 'NO' END,
              pg_catalog.has_sequence_privilege(c.oid, 'SELECT, USAGE'), CASE WHEN pg_catalog.has_sequence_privilege(c.oid, 'SELECT, USAGE') THEN pg_catalog.pg_sequence_last_value(c.oid) END,
              pg_catalog.pg_get_userbyid(c.relowner), pg_catalog.obj_description(c.oid, 'pg_class'), c.relpersistence = 'u', o.nspname, o.relname, o.attname, o.attidentity
            {FromTable} JOIN pg_catalog.pg_sequence s ON s.seqrelid = c.oid
            LEFT JOIN LATERAL (SELECT tn.nspname, t.relname, a.attname, a.attidentity FROM pg_catalog.pg_depend d JOIN pg_catalog.pg_class t ON t.oid = d.refobjid JOIN pg_catalog.pg_namespace tn ON tn.oid = t.relnamespace
              JOIN pg_catalog.pg_attribute a ON a.attrelid = t.oid AND a.attnum = d.refobjsubid
              WHERE d.classid = 'pg_catalog.pg_class'::regclass AND d.objid = c.oid AND d.refclassid = 'pg_catalog.pg_class'::regclass AND d.deptype IN ('a', 'i') LIMIT 1) o ON true
            WHERE {OfTable} AND c.relkind = 'S'
            """, [item.Schema, item.Name], cancel);
        if (rows is not [var row]) return null;
        var (type, start, increment, minimum, maximum, cache, cycles) = (row[0]!, row[1], row[2], row[3], row[4], row[5], row[6] == "YES");
        var numbers = $"START WITH {start}\n  INCREMENT BY {increment}\n  MINVALUE {minimum}\n  MAXVALUE {maximum}\n  CACHE {cache}\n  {(cycles ? "CYCLE" : "NO CYCLE")}";
        var column = row[13] is { } table ? (Table: $"{Dialect.Write(row[12]!)}.{Dialect.Write(table)}", Name: Dialect.Write(row[14]!)) : default;
        // The one of an identity column is made with the column, and cannot be made apart.
        var sql = row[15] is "a" or "d"
            ? $"ALTER TABLE {column.Table} ALTER COLUMN {column.Name} ADD GENERATED {(row[15] == "a" ? "ALWAYS" : "BY DEFAULT")} AS IDENTITY (\n  SEQUENCE NAME {FullNameOf(item)}\n  {numbers}\n)"
            : $"CREATE {(row[11] == "t" ? "UNLOGGED " : "")}SEQUENCE {FullNameOf(item)}\n  AS {type}\n  {numbers}{(column.Name == null ? "" : $";\n\nALTER SEQUENCE {FullNameOf(item)} OWNED BY {column.Table}.{column.Name}")}";
        return new(sql,
        [
            new(StoredFactKind.LastValue, row[7] == "t" ? row[8] ?? "" : null),
            .. Facts((StoredFactKind.DataType, type), (StoredFactKind.Start, start), (StoredFactKind.Increment, increment), (StoredFactKind.Minimum, minimum), (StoredFactKind.Maximum, maximum),
                (StoredFactKind.Cache, cache), (StoredFactKind.Cycle, row[6]), (StoredFactKind.Column, row[14]), (StoredFactKind.Owner, row[9]), (StoredFactKind.Comment, row[10])),
        ])
        {
            Table = row[13] == null ? null : new(row[12]!, row[13]!, ObjectKind.Table),
        };
    }
}
