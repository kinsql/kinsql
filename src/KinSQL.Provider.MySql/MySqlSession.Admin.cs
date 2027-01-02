using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using KinSQL.Core.Admin;
using KinSQL.Core.Connections;
using KinSQL.Core.Sql;

namespace KinSQL.Provider.MySql;

internal sealed partial class MySqlSession
{
    private bool IsMaria => ServerVersion.StartsWith("MariaDB", StringComparison.Ordinal);

    /// <summary>Whether it can say the steps as a tree, and measure them. MySQL can since 8.0.18.</summary>
    private bool HasTree => !IsMaria && Version.TryParse(ServerVersion.Split(' ')[^1], out var version) && version >= new Version(8, 0, 18);

    public override bool CanMeasurePlans => IsMaria || HasTree;

    protected override async Task<QueryPlan> ReadPlanAsync(SqlQuery query, bool measure, CancellationToken cancel)
    {
        if (measure && !IsMaria && !HasTree) throw new NotSupportedException();
        var words = HasTree ? measure ? "EXPLAIN ANALYZE" : "EXPLAIN FORMAT=TREE" : measure ? "ANALYZE FORMAT=JSON" : "EXPLAIN FORMAT=JSON";
        var rows = await ListAsync(query.After($"{words} "), cancel);
        var text = string.Join('\n', rows.Select(row => row[0]));
        return HasTree ? ReadTree(text, measure) : ReadJson(text, measure);
    }

    // -> Table scan on pedidos  (cost=1.25 rows=10) (actual time=0.031..0.04 rows=10 loops=1)
    [GeneratedRegex(@"^(?<space>\s*)-> (?<text>.*?)(\s+\(cost=(?<cost>[\d.e+]+)(\.\.(?<cost>[\d.e+]+))? rows=(?<rows>[\d.e+]+)\))?(\s+\((actual time=[\d.e+-]+\.\.(?<time>[\d.e+-]+) rows=(?<real>[\d.e+]+) loops=(?<loops>\d+)|never executed)\))?\s*$")]
    private static partial Regex TreeLine();

    internal static QueryPlan ReadTree(string text, bool measure)
    {
        var lines = new List<(int Space, PlanNode Node)>();
        foreach (var line in text.Split('\n'))
        {
            if (TreeLine().Match(line) is not { Success: true } match) continue;
            double? Get(string name) => match.Groups[name].Success ? Real(match.Groups[name].Value) : null;
            var words = match.Groups["text"].Value;
            var isNever = line.TrimEnd().EndsWith("(never executed)", StringComparison.Ordinal);
            lines.Add((match.Groups["space"].Length, TreeNode(words) with { Cost = Get("cost"), EstimatedRows = Get("rows"), Time = isNever ? 0 : Get("time"), Rows = isNever ? 0 : Get("real"), Loops = isNever ? 0 : Get("loops") }));
        }
        var at = 0;
        var roots = Read(-1);
        return new(roots, measure, text) { Execution = measure && roots is [{ Time: { } time }, ..] ? time : null };

        List<PlanNode> Read(int above)
        {
            var nodes = new List<PlanNode>();
            while (at < lines.Count && lines[at].Space > above)
            {
                var (space, node) = lines[at++];
                nodes.Add(node with { Children = Read(space) });
            }
            return nodes;
        }
    }

    private static PlanNode TreeNode(string text)
    {
        var colon = text.IndexOf(": ", StringComparison.Ordinal);
        var on = text.IndexOf(" on ", StringComparison.Ordinal);
        var kind = text.StartsWith("Table scan", StringComparison.Ordinal) ? PlanKind.Scan
            : text.Contains("ndex", StringComparison.Ordinal) || text.StartsWith("Single-row", StringComparison.Ordinal) || text.StartsWith("Covering", StringComparison.Ordinal) ? PlanKind.IndexScan
            : text.Contains("join", StringComparison.Ordinal) ? PlanKind.Join
            : text.StartsWith("Sort", StringComparison.Ordinal) ? PlanKind.Sort
            : text.StartsWith("Filter", StringComparison.Ordinal) ? PlanKind.Filter
            : text.StartsWith("Limit", StringComparison.Ordinal) ? PlanKind.Limit
            : text.Contains("ggregate", StringComparison.Ordinal) || text.StartsWith("Group", StringComparison.Ordinal) ? PlanKind.Group : PlanKind.Other;
        if (kind is PlanKind.Scan or PlanKind.IndexScan && on > 0)
        {
            var rest = text[(on + 4)..];
            var table = rest.Split(' ')[0].TrimEnd(',');
            // The tables that the server makes for itself are in angles.
            var isOwn = table.StartsWith('<');
            var index = rest.IndexOf(" using ", StringComparison.Ordinal) is >= 0 and var use ? rest[(use + 7)..].Split(' ')[0].TrimEnd(',') : "";
            var match = rest.IndexOf('(', StringComparison.Ordinal) is >= 0 and var open && rest.LastIndexOf(')') is var close && close > open ? rest[(open + 1)..close] : "";
            return new(kind, text[..on], index.Length > 0 ? $"{table} · {index}" : table) { Table = isOwn ? "" : table, Index = index, Match = match };
        }
        var detail = colon > 0 ? text[(colon + 2)..] : "";
        return new(kind, colon > 0 ? text[..colon] : text, detail) { Filter = kind == PlanKind.Filter ? detail : "" };
    }

    // MariaDB writes the quote of a text like it's as \', and JSON does not have that.
    [GeneratedRegex(@"\\(?<next>.)", RegexOptions.Singleline)]
    private static partial Regex Escape();

    private static string Plain(string json) => json.Contains(@"\'") ? Escape().Replace(json, match => match.Groups["next"].Value == "'" ? "'" : match.Value) : json;

    internal static QueryPlan ReadJson(string text, bool measure)
    {
        using var json = JsonDocument.Parse(Plain(text));
        var nodes = JsonNodes(json.RootElement);
        double? time = json.RootElement.TryGetProperty("query_block", out var block) ? Number(block, "r_total_time_ms") : null;
        return new(nodes, measure, text) { Execution = time };
    }

    private static double? Number(JsonElement of, string name) => !of.TryGetProperty(name, out var value) ? null
        : value.ValueKind == JsonValueKind.Number ? value.GetDouble() : value.ValueKind == JsonValueKind.String ? Real(value.GetString()) : null;
    private static string Text(JsonElement of, string name) => !of.TryGetProperty(name, out var value) ? ""
        : value.ValueKind == JsonValueKind.Array ? string.Join(", ", value.EnumerateArray().Select(item => item.ToString())) : value.ToString();

    /// <summary>The steps are the names of the objects, one inside another. What is not a step is passed through.</summary>
    private static List<PlanNode> JsonNodes(JsonElement element)
    {
        var nodes = new List<PlanNode>();
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) nodes.AddRange(JsonNodes(item));
            return nodes;
        }
        if (element.ValueKind != JsonValueKind.Object) return nodes;
        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)) continue;
            var inside = JsonNodes(property.Value);
            (PlanKind Kind, string Name)? step = property.Name switch
            {
                "nested_loop" => (PlanKind.Join, "Nested loop"),
                "filesort" or "ordering_operation" => (PlanKind.Sort, "Sort"),
                "temporary_table" => (PlanKind.Group, "Temporary table"),
                "grouping_operation" => (PlanKind.Group, "Group"),
                "duplicates_removal" => (PlanKind.Group, "Distinct"),
                "block-nl-join" => (PlanKind.Join, "Block nested loop"),
                "union_result" => (PlanKind.Other, "Union"),
                "materialized" => (PlanKind.Other, "Materialize"),
                "expression_cache" => (PlanKind.Other, "Expression cache"),
                "subqueries" or "attached_subqueries" or "optimized_away_subqueries" or "select_list_subqueries" => (PlanKind.Other, "Subquery"),
                _ => null,
            };
            if (property.Name == "table" && property.Value.ValueKind == JsonValueKind.Object) nodes.Add(TableNode(property.Value) with { Children = inside });
            // One table alone is not a loop.
            else if (step is { } known && !(property.Name == "nested_loop" && inside.Count < 2)) nodes.Add(StepNode(known.Kind, known.Name, property.Value) with { Children = inside });
            else nodes.AddRange(inside);
        }
        return nodes;
    }

    /// <summary>MariaDB adds the time of all the loops, and the other servers do not.</summary>
    private static double? PerLoop(JsonElement step, double? time) => Number(step, "r_loops") is > 1 and var loops ? time / loops : time;

    private static PlanNode StepNode(PlanKind kind, string name, JsonElement step) => step.ValueKind != JsonValueKind.Object ? new(kind, name, "") : new(kind, name, Text(step, "sort_key"))
    {
        Time = PerLoop(step, Number(step, "r_total_time_ms")),
        Rows = Number(step, "r_output_rows"),
        Loops = Number(step, "r_loops"),
    };

    private static PlanNode TableNode(JsonElement table)
    {
        var name = Text(table, "table_name");
        var (index, access) = (Text(table, "key"), Text(table, "access_type"));
        var operation = access switch
        {
            "ALL" => "Table scan",
            "index" => "Index scan",
            "range" => "Index range scan",
            "ref" or "ref_or_null" => "Index lookup",
            "eq_ref" => "Single-row index lookup",
            "const" or "system" => "Constant row",
            "fulltext" => "Full-text search",
            "" => Text(table, "message") is { Length: > 0 } message ? message : "Table",
            _ => access,
        };
        double? rows = Number(table, "r_rows"), filtered = Number(table, "r_filtered");
        return new(access is "ALL" or "" ? PlanKind.Scan : PlanKind.IndexScan, operation, index.Length > 0 ? $"{name} · {index}" : name)
        {
            Time = PerLoop(table, Number(table, "r_total_time_ms") ?? (Number(table, "r_table_time_ms") is { } read ? read + (Number(table, "r_other_time_ms") ?? 0) : null)),
            // Here the rows are the ones that were read, and after them how many of each hundred were good.
            Rows = rows is { } all ? Math.Round(all * (filtered ?? 100) / 100, 2) : null,
            Discarded = rows is { } readRows && filtered is < 100 ? Math.Round(readRows * (100 - filtered.Value) / 100, 2) : null,
            EstimatedRows = Number(table, "rows") ?? Number(table, "rows_produced_per_join") ?? Number(table, "rows_examined_per_scan"),
            Loops = Number(table, "r_loops"),
            Cost = Number(table, "cost"),
            Table = name,
            Index = index,
            Match = Text(table, "ref"),
            Filter = Text(table, "attached_condition"),
        };
    }

    public override async Task<IReadOnlyList<ServerProcess>> ListProcessesAsync(CancellationToken cancel = default)
    {
        var rows = await ListAsync("SELECT ID, USER, HOST, DB, COMMAND, TIME, STATE, INFO, UNIX_TIMESTAMP() - TIME, CONNECTION_ID() FROM information_schema.PROCESSLIST WHERE COMMAND NOT IN ('Daemon', 'Binlog Dump', 'Slave_worker', 'Slave_IO', 'Slave_SQL') ORDER BY COMMAND = 'Sleep', TIME DESC", [], cancel);
        // Not every account can see them, and then the list is still useful.
        var open = (await ListIfAllowedAsync("SELECT trx_mysql_thread_id FROM information_schema.INNODB_TRX", [], cancel)).Select(row => row[0]).ToHashSet();
        var names = (await ListIfAllowedAsync("SELECT PROCESSLIST_ID, ATTR_VALUE FROM performance_schema.session_connect_attrs WHERE ATTR_NAME = 'program_name'", [], cancel)).ToLookup(row => row[0], row => row[1]);
        var waits = (await ListIfAllowedAsync(HasTree ? """
            SELECT r.trx_mysql_thread_id, b.trx_mysql_thread_id FROM performance_schema.data_lock_waits w
            JOIN information_schema.INNODB_TRX r ON r.trx_id = w.REQUESTING_ENGINE_TRANSACTION_ID JOIN information_schema.INNODB_TRX b ON b.trx_id = w.BLOCKING_ENGINE_TRANSACTION_ID
            """ : """
            SELECT r.trx_mysql_thread_id, b.trx_mysql_thread_id FROM information_schema.INNODB_LOCK_WAITS w
            JOIN information_schema.INNODB_TRX r ON r.trx_id = w.requesting_trx_id JOIN information_schema.INNODB_TRX b ON b.trx_id = w.blocking_trx_id
            """, [], cancel)).ToLookup(row => row[0], row => long.Parse(row[1]!, CultureInfo.InvariantCulture));
        return rows.ConvertAll(row =>
        {
            var isIdle = row[4] == "Sleep";
            var state = row[6] ?? "";
            var blocked = waits[row[0]].Distinct().ToList();
            var isWaiting = blocked.Count > 0 || state.Contains("lock", StringComparison.OrdinalIgnoreCase);
            return new ServerProcess(long.Parse(row[0]!, CultureInfo.InvariantCulture), row[1] ?? "", names[row[0]].FirstOrDefault() ?? "",
                !isIdle ? ProcessState.Active : open.Contains(row[0]) ? ProcessState.IdleInTransaction : ProcessState.Idle, row[7] ?? "")
            {
                StateText = row[4] ?? "",
                Database = row[3] ?? "",
                Wait = blocked.Count > 0 && state.Length == 0 ? "row lock" : state,
                WaitType = isWaiting ? "Lock" : "",
                BlockedBy = blocked,
                InState = Time(row[5]),
                QueryStart = isIdle ? null : Moment(row[8]),
                Client = row[2] ?? "",
                IsOwn = row[0] == row[9],
                SessionMark = $"{row[1]}@{row[2]}",
                QueryMark = row[7] ?? "",
            };
        });
    }

    public override string StopStatement(ServerProcess process, bool endsSession) => string.Create(CultureInfo.InvariantCulture, $"KILL {(endsSession ? "CONNECTION" : "QUERY")} {process.Id}");

    protected override async Task<bool> StopProcessAsync(ServerProcess process, bool endsSession, CancellationToken cancel)
    {
        // The server does not compare it by itself, so it is looked at just before.
        var rows = await ListAsync("SELECT INFO FROM information_schema.PROCESSLIST WHERE ID = @p0 AND CONCAT(USER, '@', HOST) = @p1", [process.Id.ToString(CultureInfo.InvariantCulture), process.SessionMark], cancel);
        if (rows is not [var row] || (!endsSession && (row[0] ?? "") != process.QueryMark)) return false;
        await ListAsync(StopStatement(process, endsSession), [], cancel);
        return true;
    }

    public override async Task<DatabaseStatistics> MeasureAsync(string schema, CancellationToken cancel = default)
    {
        var tables = await ListAsync("""
            SELECT TABLE_NAME, TABLE_ROWS, DATA_LENGTH, INDEX_LENGTH, DATA_FREE FROM information_schema.TABLES
            WHERE TABLE_SCHEMA = @p0 AND TABLE_TYPE NOT LIKE '%VIEW%' AND TABLE_TYPE <> 'SEQUENCE' ORDER BY DATA_LENGTH + INDEX_LENGTH DESC, TABLE_NAME
            """, [schema], cancel);
        var sessions = await ListIfAllowedAsync("SELECT COUNT(*), SUM(COMMAND NOT IN ('Sleep', 'Daemon')) FROM information_schema.PROCESSLIST WHERE COMMAND <> 'Daemon'", [], cancel);
        var memory = (await ListIfAllowedAsync("SHOW GLOBAL STATUS WHERE Variable_name IN ('Innodb_buffer_pool_read_requests', 'Innodb_buffer_pool_reads')", [], cancel)).ToDictionary(row => row[0]!, row => Real(row[1]), StringComparer.OrdinalIgnoreCase);
        var (asked, read) = (memory.GetValueOrDefault("Innodb_buffer_pool_read_requests"), memory.GetValueOrDefault("Innodb_buffer_pool_reads"));
        var sizes = tables.ConvertAll(row => new TableSize(row[0]!, Integer(row[1]), Integer(row[2]), Integer(row[3])));
        return new(sizes)
        {
            TotalBytes = sizes.Sum(table => table.Total),
            DataBytes = sizes.Sum(table => table.DataBytes ?? 0),
            IndexBytes = sizes.Sum(table => table.IndexBytes ?? 0),
            Sessions = sessions is [[var count, _]] ? (int?)Integer(count) : null,
            ActiveSessions = sessions is [[_, var active]] ? (int?)Integer(active) : null,
            CacheHits = asked > 0 ? 1 - read / asked : null,
        };
    }

    public override async Task<SchemaModel> ReadModelAsync(string schema, CancellationToken cancel = default)
    {
        var columns = await ListAsync("""
            SELECT c.TABLE_NAME, c.COLUMN_NAME, c.COLUMN_TYPE, c.COLUMN_KEY = 'PRI' FROM information_schema.COLUMNS c
            JOIN information_schema.TABLES t ON t.TABLE_SCHEMA = c.TABLE_SCHEMA AND t.TABLE_NAME = c.TABLE_NAME
            WHERE c.TABLE_SCHEMA = @p0 AND t.TABLE_TYPE NOT LIKE '%VIEW%' AND t.TABLE_TYPE <> 'SEQUENCE' ORDER BY c.TABLE_NAME, c.ORDINAL_POSITION
            """, [schema], cancel);
        var links = await ListAsync("""
            SELECT k.CONSTRAINT_NAME, k.TABLE_NAME, k.COLUMN_NAME, k.REFERENCED_TABLE_SCHEMA, k.REFERENCED_TABLE_NAME, k.REFERENCED_COLUMN_NAME, r.UPDATE_RULE, r.DELETE_RULE
            FROM information_schema.KEY_COLUMN_USAGE k JOIN information_schema.REFERENTIAL_CONSTRAINTS r ON r.CONSTRAINT_SCHEMA = k.CONSTRAINT_SCHEMA AND r.TABLE_NAME = k.TABLE_NAME AND r.CONSTRAINT_NAME = k.CONSTRAINT_NAME
            WHERE k.TABLE_SCHEMA = @p0 AND r.CONSTRAINT_SCHEMA = @p0 AND k.REFERENCED_TABLE_NAME IS NOT NULL ORDER BY k.TABLE_NAME, k.CONSTRAINT_NAME, k.ORDINAL_POSITION
            """, [schema], cancel);
        var unique = await ListAsync("SELECT TABLE_NAME, INDEX_NAME, COLUMN_NAME FROM information_schema.STATISTICS WHERE TABLE_SCHEMA = @p0 AND NON_UNIQUE = 0 AND COLUMN_NAME IS NOT NULL", [schema], cancel);
        return SchemaModel.Join(columns.ConvertAll(row => (row[0]!, row[1]!, row[2]!, row[3] == "1")), links.ConvertAll(row => Array.ConvertAll(row, value => value!)), unique.ConvertAll(row => (row[0]!, row[1]!, row[2]!)));
    }
}
