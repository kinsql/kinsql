using System.Globalization;
using System.Text.Json;
using KinSQL.Core.Admin;
using KinSQL.Core.Connections;
using KinSQL.Core.Sql;

namespace KinSQL.Provider.PostgreSql;

internal sealed partial class PostgreSqlSession
{
    protected override async Task<QueryPlan> ReadPlanAsync(SqlQuery query, bool measure, CancellationToken cancel)
    {
        var rows = await ListAsync(query.After($"EXPLAIN (FORMAT JSON{(measure ? ", ANALYZE, BUFFERS" : "")}) "), cancel);
        var text = string.Join('\n', rows.Select(row => row[0]));
        return Read(text, measure);
    }

    internal static QueryPlan Read(string text, bool measure)
    {
        using var json = JsonDocument.Parse(text);
        var root = json.RootElement[0];
        return new([Node(root.GetProperty("Plan"))], measure, text) { Planning = Real(root, "Planning Time"), Execution = Real(root, "Execution Time") };
    }

    private static double? Real(JsonElement of, string name) => of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
    private static string Text(JsonElement of, string name) => !of.TryGetProperty(name, out var value) ? ""
        : value.ValueKind == JsonValueKind.Array ? string.Join(", ", value.EnumerateArray().Select(item => item.ToString())) : value.ToString();

    private static PlanNode Node(JsonElement plan)
    {
        var operation = Text(plan, "Node Type");
        var strategy = Text(plan, "Strategy");
        var kind = operation.Contains("Index", StringComparison.Ordinal) ? PlanKind.IndexScan
            : operation.EndsWith("Scan", StringComparison.Ordinal) ? PlanKind.Scan
            : operation.EndsWith("Join", StringComparison.Ordinal) || operation == "Nested Loop" ? PlanKind.Join
            : operation.Contains("Sort", StringComparison.Ordinal) ? PlanKind.Sort
            : operation is "Aggregate" or "Group" or "Unique" or "WindowAgg" or "Hash" ? PlanKind.Group
            : operation == "Limit" ? PlanKind.Limit : PlanKind.Other;
        if (operation == "Aggregate" && strategy is "Hashed" or "Sorted") operation = strategy == "Hashed" ? "HashAggregate" : "GroupAggregate";
        if (Text(plan, "Join Type") is { Length: > 0 } join and not "Inner") operation = operation == "Nested Loop" ? $"Nested Loop {join} Join" : operation.Replace("Join", $"{join} Join");
        var table = Text(plan, "Relation Name");
        if (table.Length > 0 && Text(plan, "Schema") is { Length: > 0 } schema) table = $"{schema}.{table}";
        var index = Text(plan, "Index Name");
        string First(params ReadOnlySpan<string> names)
        {
            foreach (var name in names)
            {
                if (Text(plan, name) is { Length: > 0 } found) return found;
            }
            return "";
        }
        var match = First("Index Cond", "Hash Cond", "Merge Cond", "Recheck Cond", "TID Cond");
        var detail = table.Length > 0 ? index.Length > 0 ? $"{table} · {index}" : table : First("Sort Key", "Group Key", "Hash Cond", "Merge Cond", "Join Filter", "Index Name", "CTE Name", "Function Name", "Subplan Name");
        return new(kind, operation, detail)
        {
            Time = Real(plan, "Actual Total Time"),
            Rows = Real(plan, "Actual Rows"),
            EstimatedRows = Real(plan, "Plan Rows"),
            Loops = Real(plan, "Actual Loops"),
            Cost = Real(plan, "Total Cost"),
            Discarded = Real(plan, "Rows Removed by Filter") ?? Real(plan, "Rows Removed by Join Filter"),
            Table = table,
            Index = index,
            Match = match,
            Filter = First("Filter", "Join Filter"),
            Children = plan.TryGetProperty("Plans", out var plans) ? [.. plans.EnumerateArray().Select(Node)] : [],
        };
    }

    public override async Task<IReadOnlyList<ServerProcess>> ListProcessesAsync(CancellationToken cancel = default)
    {
        // Another user only sees what is run if it is allowed to.
        var rows = await ListAsync("""
            SELECT pid, usename, application_name, state, query, wait_event_type, wait_event, pg_catalog.array_to_string(pg_catalog.pg_blocking_pids(pid), ','),
              extract(epoch FROM pg_catalog.clock_timestamp() - state_change), extract(epoch FROM query_start), host(client_addr) || CASE WHEN client_port > 0 THEN ':' || client_port ELSE '' END,
              pid = pg_catalog.pg_backend_pid(), backend_start::text, query_start::text, datname
            FROM pg_catalog.pg_stat_activity WHERE datname = pg_catalog.current_database() AND backend_type = 'client backend' ORDER BY state = 'active' DESC NULLS LAST, state LIKE 'idle in%' DESC NULLS LAST, query_start
            """, [], cancel);
        return rows.ConvertAll(row => new ServerProcess(long.Parse(row[0]!, CultureInfo.InvariantCulture), row[1] ?? "", row[2] ?? "", row[3] switch
        {
            "active" => ProcessState.Active,
            "idle" => ProcessState.Idle,
            "idle in transaction" or "idle in transaction (aborted)" => ProcessState.IdleInTransaction,
            _ => ProcessState.Other,
        }, row[4] ?? "")
        {
            StateText = row[3] ?? "",
            WaitType = row[5] ?? "",
            Wait = row[6] ?? "",
            BlockedBy = [.. (row[7] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(id => long.Parse(id, CultureInfo.InvariantCulture)).Where(id => id > 0).Distinct()],
            InState = Time(row[8]),
            QueryStart = Moment(row[9]),
            Client = row[10] ?? "",
            IsOwn = row[11] == "t",
            SessionMark = row[12] ?? "",
            QueryMark = row[13] ?? "",
            Database = row[14] ?? "",
        });
    }

    public override string StopStatement(ServerProcess process, bool endsSession) => string.Create(CultureInfo.InvariantCulture, $"pg_{(endsSession ? "terminate" : "cancel")}_backend({process.Id})");

    protected override async Task<bool> StopProcessAsync(ServerProcess process, bool endsSession, CancellationToken cancel)
    {
        // Its number could be of another session by now, or it could be running something else.
        var rows = await ListAsync($"""
            SELECT pg_catalog.{StopStatement(process, endsSession)} FROM pg_catalog.pg_stat_activity
            WHERE pid = @p0::int AND backend_start = @p1::timestamptz{(endsSession ? "" : " AND query_start = @p2::timestamptz AND state = 'active'")}
            """, endsSession ? [process.Id.ToString(CultureInfo.InvariantCulture), process.SessionMark] : [process.Id.ToString(CultureInfo.InvariantCulture), process.SessionMark, process.QueryMark], cancel);
        return rows is [["t"]];
    }

    public override async Task<DatabaseStatistics> MeasureAsync(string schema, CancellationToken cancel = default)
    {
        var tables = await ListAsync("""
            SELECT c.relname, CASE WHEN c.reltuples > 0 OR (c.reltuples = 0 AND c.relpages = 0) THEN c.reltuples::bigint END, pg_catalog.pg_table_size(c.oid), pg_catalog.pg_indexes_size(c.oid)
            FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = @p0 AND c.relkind IN ('r', 'm') ORDER BY pg_catalog.pg_total_relation_size(c.oid) DESC, c.relname
            """, [schema], cancel);
        var all = await ListAsync("""
            SELECT pg_catalog.pg_database_size(pg_catalog.current_database()),
              (SELECT sum(pg_catalog.pg_table_size(c.oid)) FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace WHERE c.relkind IN ('r', 'm') AND n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema'),
              (SELECT sum(pg_catalog.pg_indexes_size(c.oid)) FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace WHERE c.relkind IN ('r', 'm') AND n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema'),
              (SELECT count(*) FROM pg_catalog.pg_stat_activity WHERE datname = pg_catalog.current_database() AND backend_type = 'client backend'),
              (SELECT count(*) FROM pg_catalog.pg_stat_activity WHERE datname = pg_catalog.current_database() AND backend_type = 'client backend' AND state = 'active'),
              (SELECT blks_hit::float8 / NULLIF(blks_hit + blks_read, 0) FROM pg_catalog.pg_stat_database WHERE datname = pg_catalog.current_database())
            """, [], cancel);
        var row = all[0];
        return new(tables.ConvertAll(table => new TableSize(table[0]!, Integer(table[1]), Integer(table[2]), Integer(table[3]))))
        {
            TotalBytes = Integer(row[0]),
            DataBytes = Integer(row[1]) ?? 0,
            IndexBytes = Integer(row[2]) ?? 0,
            Sessions = (int?)Integer(row[3]),
            ActiveSessions = (int?)Integer(row[4]),
            CacheHits = Real(row[5]),
        };
    }

    public override async Task<SchemaModel> ReadModelAsync(string schema, CancellationToken cancel = default)
    {
        var columns = await ListAsync("""
            SELECT c.relname, a.attname, pg_catalog.format_type(a.atttypid, a.atttypmod), COALESCE(a.attnum = ANY (x.indkey), false)
            FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
            LEFT JOIN pg_catalog.pg_index x ON x.indrelid = c.oid AND x.indisprimary
            WHERE n.nspname = @p0 AND c.relkind IN ('r', 'p') AND NOT c.relispartition ORDER BY c.relname, a.attnum
            """, [schema], cancel);
        var links = await ListAsync("""
            SELECT k.conname, c.relname, a.attname, tn.nspname, t.relname, ta.attname, k.confupdtype, k.confdeltype
            FROM pg_catalog.pg_constraint k JOIN pg_catalog.pg_class c ON c.oid = k.conrelid JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_catalog.pg_class t ON t.oid = k.confrelid JOIN pg_catalog.pg_namespace tn ON tn.oid = t.relnamespace
            CROSS JOIN LATERAL unnest(k.conkey, k.confkey) WITH ORDINALITY AS p (own, other, place)
            JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid AND a.attnum = p.own JOIN pg_catalog.pg_attribute ta ON ta.attrelid = t.oid AND ta.attnum = p.other
            WHERE n.nspname = @p0 AND k.contype = 'f' AND k.conparentid = 0 AND NOT c.relispartition ORDER BY c.relname, k.conname, p.place
            """, [schema], cancel);
        var unique = await ListAsync("""
            SELECT c.relname, x.indexrelid, a.attname FROM pg_catalog.pg_index x JOIN pg_catalog.pg_class c ON c.oid = x.indrelid JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid AND a.attnum = ANY (x.indkey)
            WHERE n.nspname = @p0 AND x.indisunique AND x.indpred IS NULL AND x.indexprs IS NULL
            """, [schema], cancel);
        static string Action(string? letter) => letter switch { "r" => "RESTRICT", "c" => "CASCADE", "n" => "SET NULL", "d" => "SET DEFAULT", _ => "NO ACTION" };
        return SchemaModel.Join(columns.ConvertAll(row => (row[0]!, row[1]!, row[2]!, row[3] == "t")), links.ConvertAll(row => new[] { row[0]!, row[1]!, row[2]!, row[3]!, row[4]!, row[5]!, Action(row[6]), Action(row[7]) }), unique.ConvertAll(row => (row[0]!, row[1]!, row[2]!)));
    }
}
