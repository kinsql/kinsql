using KinSQL.Core.Connections;
using KinSQL.Core.Transfer;

namespace KinSQL.Provider.PostgreSql;

internal sealed partial class PostgreSqlSession
{
    // The moment in which it started has millionths of a second, so no other server has it.
    private const string Place = "SELECT extract(epoch FROM pg_catalog.pg_postmaster_start_time())::text, pg_catalog.current_database(), current_user";

    public override async Task<ServerPlace> ReadPlaceAsync(CancellationToken cancel = default) => await ListAsync(Place, [], cancel) is [[{ } server, { } database, { } account]] ? new(server, database, account) : throw new InvalidOperationException("The server does not say which one it is");

    public override async Task<TransferTarget> InspectTargetAsync(SchemaObject item, CancellationToken cancel = default)
    {
        var place = await ReadPlaceAsync(cancel);
        var (table, details) = (await DescribeAsync(item.Schema, item.Name, cancel), await InspectAsync(item, cancel));
        string[] names = [item.Schema, item.Name];
        // KinSQL changes the setting for itself. The other value is the one that the account or the database started with.
        var server = (await ListAsync("""
            SELECT pg_catalog.pg_is_in_recovery(), (SELECT reset_val FROM pg_catalog.pg_settings WHERE name = 'default_transaction_read_only'),
              (SELECT pg_catalog.pg_encoding_to_char(encoding) FROM pg_catalog.pg_database WHERE datname = pg_catalog.current_database())
            """, [], cancel))[0];
        var kind = await ListAsync($"SELECT c.relkind, c.relrowsecurity, pg_catalog.has_schema_privilege(n.oid, 'USAGE') {FromTable} WHERE {OfTable}", names, cancel);
        // The types that come with the server have low numbers. citext is an extension that compares without the case.
        var columns = (await ListAsync($"""
            SELECT a.attname, a.attidentity = 'a', pg_catalog.has_column_privilege(c.oid, a.attnum, 'INSERT'), t.oid < 16384,
              t.typname = 'citext' OR NOT COALESCE(l.collisdeterministic, true),
              (SELECT pg_catalog.string_agg(e.enumlabel, chr(31) ORDER BY e.enumsortorder) FROM pg_catalog.pg_enum e WHERE e.enumtypid = t.oid)
            {FromTable} JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
            JOIN pg_catalog.pg_type t ON t.oid = a.atttypid LEFT JOIN pg_catalog.pg_collation l ON l.oid = a.attcollation WHERE {OfTable}
            """, names, cancel)).ToDictionary(row => row[0]!);
        var triggers = await ListAsync($"""
            SELECT t.tgname, CASE WHEN t.tgtype & 2 = 2 THEN 'BEFORE INSERT' ELSE 'AFTER INSERT' END {FromTable} JOIN pg_catalog.pg_trigger t ON t.tgrelid = c.oid
            WHERE {OfTable} AND NOT t.tgisinternal AND t.tgtype & 4 = 4 AND t.tgenabled IN ('O', 'A')
            UNION ALL SELECT r.rulename, 'RULE' {FromTable} JOIN pg_catalog.pg_rewrite r ON r.ev_class = c.oid WHERE {OfTable} AND r.ev_type = '3' AND r.ev_enabled IN ('O', 'A') ORDER BY 1
            """, names, cancel);
        var encoding = server[2] switch { "UTF8" or "SQL_ASCII" or null => "", "LATIN1" => "iso-8859-1", "WIN1252" => "windows-1252", var other => other };
        var forbidden = columns.Values.Where(row => row[2] != "t").Select(row => row[0]!).ToHashSet();
        return new(item, place, table, details, table.Columns.Select(column => columns.GetValueOrDefault(column.Name) is not { } row ? Dialect.TypeOf(column.Type) : Dialect.TypeOf(column.Type) with
        {
            Encoding = encoding,
            IsOfTheServer = row[3] == "t",
            Choices = Split(row[5]),
        }).ToList())
        {
            Problem = kind is not [[{ } relation, var hasPolicies, var canUse]] ? TargetProblem.NotATable
                : relation is "v" or "m" ? TargetProblem.View
                : relation is not ("r" or "p") ? TargetProblem.NotATable
                : server[0] == "t" ? TargetProblem.ReadOnlyServer
                : server[1] == "on" ? TargetProblem.ReadOnlyAccount
                : canUse != "t" || table.Columns.All(column => forbidden.Contains(column.Name)) ? TargetProblem.NoPermission : TargetProblem.None,
            HasRowPolicies = kind is [[_, "t", _]],
            Triggers = triggers.ConvertAll(row => $"{row[0]} ({row[1]})"),
            LooseColumns = columns.Values.Where(row => row[4] == "t").Select(row => row[0]!).ToHashSet(),
            ClosedColumns = columns.Values.Where(row => row[1] == "t").Select(row => row[0]!).Concat(forbidden).ToHashSet(),
            CounterStays = true,
        };
    }
}
