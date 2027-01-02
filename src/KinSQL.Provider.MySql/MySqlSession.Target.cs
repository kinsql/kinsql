using System.Globalization;
using KinSQL.Core.Connections;
using KinSQL.Core.Transfer;

namespace KinSQL.Provider.MySql;

internal sealed partial class MySqlSession
{
    private async Task<Dictionary<string, string>> ReadVariablesAsync(CancellationToken cancel)
    {
        // Each server only has some of them.
        var rows = await ListAsync("""
            SHOW GLOBAL VARIABLES WHERE Variable_name IN
              ('hostname', 'port', 'datadir', 'server_id', 'server_uuid', 'read_only', 'super_read_only', 'innodb_read_only', 'sql_mode')
            """, [], cancel);
        return rows.ToDictionary(row => row[0]!.ToLowerInvariant(), row => row[1] ?? "");
    }

    private async Task<ServerPlace> PlaceOfAsync(Dictionary<string, string> variables, CancellationToken cancel)
    {
        // A copy of a whole machine has the same names, but it did not start at the same time.
        var uptime = await ListAsync("SHOW GLOBAL STATUS LIKE 'Uptime'", [], cancel);
        var row = (await ListAsync("SELECT UNIX_TIMESTAMP(), CURRENT_USER()", [], cancel))[0];
        var server = string.Join('|', new[] { "hostname", "port", "datadir", "server_id", "server_uuid" }.Select(name => variables.GetValueOrDefault(name, "")));
        // Here a database and a schema are the same, and the one of a table is in its name.
        return new(server, "", row[1] ?? "", long.Parse(row[0]!, CultureInfo.InvariantCulture) - (uptime is [[_, { } seconds]] ? long.Parse(seconds, CultureInfo.InvariantCulture) : 0));
    }

    public override async Task<ServerPlace> ReadPlaceAsync(CancellationToken cancel = default) => await PlaceOfAsync(await ReadVariablesAsync(cancel), cancel);

    public override async Task<TransferTarget> InspectTargetAsync(SchemaObject item, CancellationToken cancel = default)
    {
        var variables = await ReadVariablesAsync(cancel);
        var place = await PlaceOfAsync(variables, cancel);
        var (table, details) = (await DescribeAsync(item.Schema, item.Name, cancel), await InspectAsync(item, cancel));
        string[] names = [item.Schema, item.Name];
        var kind = await ListAsync("SELECT TABLE_TYPE, ENGINE FROM information_schema.TABLES WHERE TABLE_SCHEMA = @p0 AND TABLE_NAME = @p1", names, cancel);
        // The privileges are the ones of this account, from wherever they come.
        var columns = (await ListAsync("""
            SELECT COLUMN_NAME, CHARACTER_SET_NAME, COLLATION_NAME, PRIVILEGES FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = @p0 AND TABLE_NAME = @p1
            """, names, cancel)).ToDictionary(row => row[0]!);
        var triggers = await ListAsync("""
            SELECT TRIGGER_NAME, ACTION_TIMING FROM information_schema.TRIGGERS
            WHERE EVENT_OBJECT_SCHEMA = @p0 AND EVENT_OBJECT_TABLE = @p1 AND EVENT_MANIPULATION = 'INSERT' ORDER BY TRIGGER_NAME
            """, names, cancel);
        var refusesZeros = variables.GetValueOrDefault("sql_mode", "").Contains("NO_ZERO_DATE", StringComparison.OrdinalIgnoreCase);
        var isLonger = IsMaria && Release >= new Version(11, 5);
        var closed = columns.Values.Where(row => row[3]?.Contains("insert", StringComparison.OrdinalIgnoreCase) != true).Select(row => row[0]!).ToHashSet();
        return new(item, place, table, details, table.Columns.Select(TypeOfColumn).ToList())
        {
            Problem = kind is [["VIEW", _]] ? TargetProblem.View
                // The others keep nothing, or keep it in another server.
                : kind is not [["BASE TABLE" or "SYSTEM VERSIONED", not ("FEDERATED" or "BLACKHOLE")]] ? TargetProblem.NotATable
                : new[] { "read_only", "super_read_only", "innodb_read_only" }.Any(name => variables.GetValueOrDefault(name, "OFF") is not ("OFF" or "0")) ? TargetProblem.ReadOnlyServer
                : table.Columns.All(column => closed.Contains(column.Name)) ? TargetProblem.NoPermission : TargetProblem.None,
            Triggers = triggers.ConvertAll(row => $"{row[0]} ({row[1]} INSERT)"),
            // All of them take as equal texts with other spaces at the end, or other letters. Only these ones do not.
            LooseColumns = columns.Values.Where(row => row[2] is not (null or "binary" or "utf8mb4_0900_bin")).Select(row => row[0]!).ToHashSet(),
            ClosedColumns = closed,
            NullGetsNumber = true,
        };

        ColumnType TypeOfColumn(TableColumn column)
        {
            var found = Dialect.TypeOf(column.Type);
            return found with
            {
                Encoding = columns.GetValueOrDefault(column.Name)?[1] switch { null or "utf8mb4" or "binary" => "", "utf8" or "utf8mb3" => "utf8mb3", "latin1" => "windows-1252", var other => other },
                RefusesZeroDates = refusesZeros && found.Family is TypeFamily.Date or TypeFamily.Moment,
                Moments = found.Moments != null && isLonger ? (MySqlDialect.Moments.First, "2106-02-07 06:28:15") : found.Moments,
            };
        }
    }
}
