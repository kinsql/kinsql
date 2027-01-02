using KinSQL.Core.Connections;
using MySqlConnector;

namespace KinSQL.Provider.MySql;

internal sealed partial class MySqlSession
{
    /// <summary>MariaDB also lists a sequence as a table with one row, that has these columns.</summary>
    private static readonly string[] SequenceColumns =
        ["next_not_cached_value", "minimum_value", "maximum_value", "start_value", "increment", "cache_size", "cycle_option", "cycle_count"];

    /// <summary>MySQL has none, and MariaDB has them since 10.3.</summary>
    private bool HasSequences => ServerVersion.StartsWith("MariaDB ", StringComparison.Ordinal) && Version.TryParse(ServerVersion[8..], out var version) && version >= new Version(10, 3);

    public override IReadOnlyList<StoredKind> StoredKinds => HasSequences
        ? [StoredKind.Function, StoredKind.Procedure, StoredKind.Trigger, StoredKind.Sequence, StoredKind.Event]
        : [StoredKind.Function, StoredKind.Procedure, StoredKind.Trigger, StoredKind.Event];

    public override bool HidesForbidden => true;

    protected override async Task<IReadOnlyList<StoredObject>> ReadStoredAsync(string schema, StoredKind kind, CancellationToken cancel)
    {
        var rows = await ListAsync(kind switch
        {
            StoredKind.Function or StoredKind.Procedure => $"SELECT ROUTINE_NAME, '' FROM information_schema.ROUTINES WHERE ROUTINE_SCHEMA = @p0 AND ROUTINE_TYPE = '{TypeOf(kind)}' ORDER BY ROUTINE_NAME",
            StoredKind.Trigger => "SELECT TRIGGER_NAME, EVENT_OBJECT_TABLE FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA = @p0 ORDER BY TRIGGER_NAME",
            StoredKind.Sequence => "SELECT TABLE_NAME, '' FROM information_schema.TABLES WHERE TABLE_SCHEMA = @p0 AND TABLE_TYPE = 'SEQUENCE' ORDER BY TABLE_NAME",
            _ => "SELECT EVENT_NAME, '' FROM information_schema.EVENTS WHERE EVENT_SCHEMA = @p0 ORDER BY EVENT_NAME",
        }, [schema], cancel);
        return rows.ConvertAll(row => new StoredObject(schema, row[0]!, kind, Table: row[1]!));
    }

    private static string TypeOf(StoredKind kind) => kind == StoredKind.Function ? "FUNCTION" : "PROCEDURE";

    protected override Task<StoredDetails?> ReadStoredAsync(StoredObject item, CancellationToken cancel) => item.Kind switch
    {
        StoredKind.Function or StoredKind.Procedure => InspectRoutineAsync(item, cancel),
        StoredKind.Trigger => InspectTriggerAsync(item, cancel),
        StoredKind.Sequence => InspectSequenceAsync(item, cancel),
        StoredKind.Event => InspectEventAsync(item, cancel),
        _ => throw new NotSupportedException($"{ServerVersion} has no {item.Kind}"),
    };

    private async Task<StoredDetails?> InspectRoutineAsync(StoredObject item, CancellationToken cancel)
    {
        string[] name = [item.Schema, item.Name];
        var about = Exact(await ListAsync($"""
            SELECT ROUTINE_NAME, DTD_IDENTIFIER, IS_DETERMINISTIC, SQL_DATA_ACCESS, SECURITY_TYPE, DEFINER, CREATED, LAST_ALTERED, ROUTINE_COMMENT
            FROM information_schema.ROUTINES WHERE ROUTINE_SCHEMA = @p0 AND ROUTINE_NAME = @p1 AND ROUTINE_TYPE = '{TypeOf(item.Kind)}'
            """, name, cancel), item);
        if (about == null) return null;
        // The number 0 is what a function returns.
        var arguments = await ListAsync($"""
            SELECT PARAMETER_MODE, PARAMETER_NAME, DTD_IDENTIFIER FROM information_schema.PARAMETERS
            WHERE SPECIFIC_SCHEMA = @p0 AND SPECIFIC_NAME = @p1 AND ROUTINE_TYPE = '{TypeOf(item.Kind)}' AND ORDINAL_POSITION > 0 ORDER BY ORDINAL_POSITION
            """, name, cancel);
        var isFunction = item.Kind == StoredKind.Function;
        return new(await CreateTextAsync(TypeOf(item.Kind), item, 2, cancel), Facts(
            (StoredFactKind.Arguments, string.Join(", ", arguments.Select(row => isFunction ? $"{row[1]} {row[2]}" : $"{row[0]} {row[1]} {row[2]}"))),
            (StoredFactKind.Returns, isFunction ? about[1] : null),
            (StoredFactKind.Behavior, about[2] == "YES" ? "DETERMINISTIC" : "NOT DETERMINISTIC"),
            (StoredFactKind.DataAccess, about[3]),
            (StoredFactKind.Security, about[4]),
            (StoredFactKind.Owner, about[5]),
            (StoredFactKind.Created, about[6]),
            (StoredFactKind.Changed, about[7]),
            (StoredFactKind.Comment, about[8])));
    }

    private async Task<StoredDetails?> InspectTriggerAsync(StoredObject item, CancellationToken cancel)
    {
        var about = Exact(await ListAsync("""
            SELECT TRIGGER_NAME, ACTION_TIMING, EVENT_MANIPULATION, EVENT_OBJECT_SCHEMA, EVENT_OBJECT_TABLE, DEFINER, CREATED
            FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA = @p0 AND TRIGGER_NAME = @p1
            """, [item.Schema, item.Name], cancel), item);
        return about == null ? null : new(await CreateTextAsync("TRIGGER", item, 2, cancel), Facts(
            (StoredFactKind.Moment, $"{about[1]} {about[2]}"),
            (StoredFactKind.Owner, about[5]),
            (StoredFactKind.Created, about[6])))
        {
            Table = new(about[3]!, about[4]!, ObjectKind.Table),
        };
    }

    private async Task<StoredDetails?> InspectSequenceAsync(StoredObject item, CancellationToken cancel)
    {
        var about = Exact(await ListAsync("SELECT TABLE_NAME, TABLE_COMMENT FROM information_schema.TABLES WHERE TABLE_SCHEMA = @p0 AND TABLE_NAME = @p1 AND TABLE_TYPE = 'SEQUENCE'", [item.Schema, item.Name], cancel), item);
        if (about == null) return null;
        var sql = await CreateTextAsync("SEQUENCE", item, 1, cancel);
        // To read it as a table does not take a number.
        var numbers = await UnlessDeniedAsync(async () => await ListAsync(
            $"SELECT start_value, increment, minimum_value, maximum_value, cache_size, cycle_option, next_not_cached_value FROM {Dialect.Quote(item.Schema)}.{Dialect.Quote(item.Name)}", [], cancel));
        if (numbers == null) return new(sql, [new(StoredFactKind.NextValue, null), .. Facts((StoredFactKind.Comment, about[1]))]);
        return new(sql, numbers is not [var row] ? [] : Facts(
            (StoredFactKind.NextValue, row[6]),
            (StoredFactKind.Start, row[0]),
            (StoredFactKind.Increment, row[1]),
            (StoredFactKind.Minimum, row[2]),
            (StoredFactKind.Maximum, row[3]),
            (StoredFactKind.Cache, row[4]),
            (StoredFactKind.Cycle, row[5] == "0" ? "NO" : "YES"),
            (StoredFactKind.Comment, about[1])));
    }

    private async Task<StoredDetails?> InspectEventAsync(StoredObject item, CancellationToken cancel)
    {
        var about = Exact(await ListAsync("""
            SELECT EVENT_NAME, EVENT_TYPE, EXECUTE_AT, INTERVAL_VALUE, INTERVAL_FIELD, STARTS, ENDS, STATUS, ON_COMPLETION, LAST_EXECUTED, TIME_ZONE, DEFINER, CREATED, LAST_ALTERED, EVENT_COMMENT, @@event_scheduler
            FROM information_schema.EVENTS WHERE EVENT_SCHEMA = @p0 AND EVENT_NAME = @p1
            """, [item.Schema, item.Name], cancel), item);
        if (about == null) return null;
        var facts = Facts(
            (StoredFactKind.State, about[7]),
            // An event that is enabled does not run if this is off.
            (StoredFactKind.Scheduler, about[15] switch { "1" => "ON", "0" => "OFF", var text => text }),
            (StoredFactKind.Schedule, about[1] == "ONE TIME" ? $"AT {about[2]}" : $"EVERY {about[3]} {about[4]}"),
            (StoredFactKind.Starts, about[5]),
            (StoredFactKind.Ends, about[6]),
            (StoredFactKind.Completion, about[8]),
            (StoredFactKind.TimeZone, about[10]),
            (StoredFactKind.Owner, about[11]),
            (StoredFactKind.Created, about[12]),
            (StoredFactKind.Changed, about[13]),
            (StoredFactKind.Comment, about[14]));
        facts.Insert(3, new(StoredFactKind.LastRun, about[9] ?? ""));
        return new(await CreateTextAsync("EVENT", item, 3, cancel), facts);
    }

    /// <summary>In some servers, a name with other capitals or accents is the same for the list and another one for the order.</summary>
    private static string?[]? Exact(List<string?[]> rows, StoredObject item) => rows.Find(row => row[0] == item.Name) ?? rows.FirstOrDefault();

    /// <param name="column">Where the server gives the text. It is empty there if the account can run it and not see it.</param>
    private async Task<string?> CreateTextAsync(string type, StoredObject item, int column, CancellationToken cancel) =>
        await UnlessDeniedAsync(async () => await ListAsync($"SHOW CREATE {type} {Dialect.Quote(item.Schema)}.{Dialect.Quote(item.Name)}", [], cancel)) is [var row] ? row[column] : null;

    /// <returns>Null if it is not allowed. Any other error is an error.</returns>
    private static async Task<List<string?[]>?> UnlessDeniedAsync(Func<Task<List<string?[]>>> read)
    {
        try
        {
            return await read();
        }
        catch (MySqlException e) when (e.ErrorCode is MySqlErrorCode.TableAccessDenied or MySqlErrorCode.ColumnAccessDenied or MySqlErrorCode.DatabaseAccessDenied
            or MySqlErrorCode.PrecedureAccessDenied or MySqlErrorCode.SpecifiedAccessDeniedError)
        {
            return null;
        }
    }
}
