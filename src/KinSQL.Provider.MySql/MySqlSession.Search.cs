using System.Text;
using KinSQL.Core.Connections;

namespace KinSQL.Provider.MySql;

internal sealed partial class MySqlSession
{
    private const string NotOfTheSystem = "NOT IN ('information_schema', 'mysql', 'performance_schema', 'sys')";

    // The names of each list can have another collation, also one where a capital is another letter. Here they all have the same one.
    private static string Named(string column) => $"CONVERT({column} USING utf8mb4) COLLATE utf8mb4_bin";
    private static string Has(string column) => $"CONVERT({column} USING utf8mb4) COLLATE utf8mb4_general_ci LIKE @p1";

    /// <remarks>The server only lists what the account can use. Each list is read once: MariaDB and MySQL 5.7 open all the tables for it.</remarks>
    public override async Task<FoundPage> SearchAsync(string text, int offset, int limit, CancellationToken cancel = default)
    {
        var listed = await FindListedAsync(text, cancel);
        // The columns of a sequence are always the same ones, and nobody looks for them.
        List<Listed> sequences = SequenceColumns.Any(column => column.Contains(text, StringComparison.OrdinalIgnoreCase)) ? [.. _listed.Where(item => item.Kind == FoundNumber(StoredKind.Sequence))] : [];
        var notOfASequence = sequences.Count == 0 ? "" : $"AND (COLUMN_NAME NOT IN ('{string.Join("', '", SequenceColumns)}') OR (TABLE_SCHEMA, TABLE_NAME) NOT IN ({string.Join(", ", sequences.Select((_, i) => $"(@p{2 * i + 3}, @p{2 * i + 4})"))}))";
        // A unique index is a unique key. MariaDB hides REFERENTIAL_CONSTRAINTS and TABLE_CONSTRAINTS from an account that can only read, and not KEY_COLUMN_USAGE.
        var rows = await ListAsync($"""
            SELECT k, n, s, o, k = 1, CASE WHEN n = @p0 THEN 0 WHEN n COLLATE utf8mb4_general_ci = @p0 THEN 1 WHEN n COLLATE utf8mb4_general_ci LIKE @p2 THEN 2 ELSE 3 END AS place FROM (
              SELECT CASE WHEN TABLE_TYPE LIKE '%VIEW%' THEN 1 ELSE 0 END AS k, {Named("TABLE_NAME")} AS n, {Named("TABLE_SCHEMA")} AS s, {Named("TABLE_NAME")} AS o
              FROM information_schema.TABLES WHERE TABLE_SCHEMA {NotOfTheSystem} AND {Has("TABLE_NAME")} AND TABLE_TYPE <> 'SEQUENCE'
              UNION ALL SELECT 2, {Named("COLUMN_NAME")}, {Named("TABLE_SCHEMA")}, {Named("TABLE_NAME")}
              FROM information_schema.COLUMNS WHERE TABLE_SCHEMA {NotOfTheSystem} AND {Has("COLUMN_NAME")} {notOfASequence}
              UNION ALL SELECT CASE WHEN INDEX_NAME = 'PRIMARY' THEN 3 WHEN NON_UNIQUE = 0 THEN 4 ELSE 6 END, {Named("INDEX_NAME")}, {Named("TABLE_SCHEMA")}, {Named("TABLE_NAME")}
              FROM information_schema.STATISTICS WHERE TABLE_SCHEMA {NotOfTheSystem} AND SEQ_IN_INDEX = 1 AND {Has("INDEX_NAME")}
              UNION ALL SELECT 5, {Named("CONSTRAINT_NAME")}, {Named("TABLE_SCHEMA")}, {Named("TABLE_NAME")}
              FROM information_schema.KEY_COLUMN_USAGE WHERE TABLE_SCHEMA {NotOfTheSystem} AND REFERENCED_TABLE_NAME IS NOT NULL AND ORDINAL_POSITION = 1 AND {Has("CONSTRAINT_NAME")}) f
            ORDER BY place, k, n COLLATE utf8mb4_general_ci, n, s, o LIMIT {offset + limit + 1}
            """, [.. Wanted(text), .. sequences.SelectMany(item => new[] { item.Schema, item.Name })], cancel);
        // A search that was stopped can end without an error and with only a part.
        cancel.ThrowIfCancellationRequested();
        // No kind is in both lists, so what goes first between them is only how well the name matches and the kind.
        var page = rows.Select(row => (Place: (int)Number(row[5])!, Kind: (int)Number(row[0])!, Row: row[..5])).Concat(listed)
            .OrderBy(one => one.Place).ThenBy(one => one.Kind).Skip(offset).Take(limit + 1).Select(one => one.Row).ToList();
        await MarkViewsAsync(page, cancel);
        return PageOf(page, limit);
    }

    /// <summary>How long the list of routines, triggers, events and sequences is good for. After that it is read again when somebody starts to search.</summary>
    private static readonly TimeSpan ListLasts = TimeSpan.FromSeconds(30);

    /// <param name="Kind">Its number in the results.</param>
    /// <param name="Letters">How the server compares its name: four digits for each letter, the same ones for a, A and á.</param>
    private sealed record Listed(int Kind, string Name, string Schema, string Owner, string Letters);

    private readonly SemaphoreSlim _listing = new(1);
    private List<Listed> _listed = [];
    private long? _listedAt;

    /// <remarks>
    /// To list the triggers, MariaDB and MySQL 5.7 open a file for each table and another one for each trigger. With hundreds of them it takes longer
    /// than all the rest of a search, so it is not done for each letter that somebody writes.
    /// </remarks>
    public override Task PrepareSearchAsync(CancellationToken cancel = default) => ListForSearchesAsync(ListLasts, cancel);

    /// <param name="lasts">An older list is read again.</param>
    private async Task ListForSearchesAsync(TimeSpan lasts, CancellationToken cancel)
    {
        // Who comes when somebody is already reading it waits for that one.
        await _listing.WaitAsync(cancel);
        try
        {
            if (_listedAt is { } at && Environment.TickCount64 - at < lasts.TotalMilliseconds) return;
            var now = Environment.TickCount64;
            var sequences = HasSequences ? $"\n  UNION ALL SELECT {FoundNumber(StoredKind.Sequence)}, {Named("TABLE_NAME")}, {Named("TABLE_SCHEMA")}, {Named("TABLE_NAME")} FROM information_schema.TABLES WHERE TABLE_TYPE = 'SEQUENCE'" : "";
            var rows = await ListAsync($"""
                SELECT k, n, s, o, {LettersOf("n")} FROM (
                  SELECT IF(ROUTINE_TYPE = 'FUNCTION', {FoundNumber(StoredKind.Function)}, {FoundNumber(StoredKind.Procedure)}) AS k, {Named("ROUTINE_NAME")} AS n, {Named("ROUTINE_SCHEMA")} AS s, {Named("ROUTINE_NAME")} AS o
                  FROM information_schema.ROUTINES WHERE ROUTINE_SCHEMA {NotOfTheSystem} AND ROUTINE_TYPE IN ('FUNCTION', 'PROCEDURE')
                  UNION ALL SELECT {FoundNumber(StoredKind.Trigger)}, {Named("TRIGGER_NAME")}, {Named("TRIGGER_SCHEMA")}, {Named("EVENT_OBJECT_TABLE")} FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA {NotOfTheSystem}
                  UNION ALL SELECT {FoundNumber(StoredKind.Event)}, {Named("EVENT_NAME")}, {Named("EVENT_SCHEMA")}, {Named("EVENT_NAME")} FROM information_schema.EVENTS WHERE EVENT_SCHEMA {NotOfTheSystem}{sequences}) l
                """, [], cancel);
            // If it was stopped, it can be only a part, and it would be used for the next ones.
            cancel.ThrowIfCancellationRequested();
            _listed = rows.ConvertAll(row => new Listed((int)Number(row[0])!, row[1]!, row[2]!, row[3]!, row[4]!));
            _listedAt = now;
        }
        finally
        {
            _listing.Release();
        }
    }

    public override void ForgetSearch() => _listedAt = null;

    private static string LettersOf(string text) => $"HEX(WEIGHT_STRING(CONVERT({text} USING utf8mb4) COLLATE utf8mb4_general_ci))";

    /// <summary>The routines, triggers, events and sequences with a part of a name. The ones of a kind are in the order of the results.</summary>
    private async Task<IEnumerable<(int Place, int Kind, string?[] Row)>> FindListedAsync(string text, CancellationToken cancel)
    {
        // Who is writing does not wait because a time ended.
        await ListForSearchesAsync(TimeSpan.MaxValue, cancel);
        if (_listed.Count == 0) return [];
        // The server knows the letters of all the languages. For the simple ones it is their capital, and a far server is not asked.
        var letters = Ascii.IsValid(text) ? string.Concat(text.Select(letter => $"{(int)char.ToUpperInvariant(letter):X4}"))
            : (await ListAsync($"SELECT {LettersOf("@p0")}", [text], cancel)).Single()[0]!;
        return _listed.Select(item => (Place: PlaceOf(item), item.Kind, Item: item)).Where(one => one.Place < 4)
            .OrderBy(one => one.Item.Letters, StringComparer.Ordinal).ThenBy(one => one.Item.Name, StringComparer.Ordinal)
            .ThenBy(one => one.Item.Schema, StringComparer.Ordinal).ThenBy(one => one.Item.Owner, StringComparer.Ordinal)
            .Select(one => (one.Place, one.Kind, new string?[] { $"{one.Kind}", one.Item.Name, one.Item.Schema, one.Item.Owner, "0" }));

        int PlaceOf(Listed item)
        {
            if (item.Name == text) return 0;
            var at = item.Letters.IndexOf(letters, StringComparison.Ordinal);
            // The digits of two letters can look like the ones of another.
            while (at > 0 && at % 4 != 0) at = item.Letters.IndexOf(letters, at + 1, StringComparison.Ordinal);
            return at < 0 ? 4 : at > 0 ? 3 : item.Letters.Length == letters.Length ? 1 : 2;
        }
    }

    /// <summary>The list of columns does not say which ones are of a view. To ask for the exact names is fast, and to join both lists is not.</summary>
    private async Task MarkViewsAsync(List<string?[]> rows, CancellationToken cancel)
    {
        var owners = rows.Where(row => row[0] == "2").Select(row => (Schema: row[2]!, Name: row[3]!)).Distinct().ToList();
        if (owners.Count == 0) return;
        var views = await ListAsync(string.Join(" UNION ALL ", owners.Select((_, i) =>
            $"SELECT {i} FROM information_schema.TABLES WHERE TABLE_SCHEMA = @p{2 * i} AND TABLE_NAME = @p{2 * i + 1} AND TABLE_TYPE LIKE '%VIEW%'")), [.. owners.SelectMany(owner => new[] { owner.Schema, owner.Name })], cancel);
        var known = views.Select(row => owners[int.Parse(row[0]!, System.Globalization.CultureInfo.InvariantCulture)]).ToHashSet();
        foreach (var row in rows) if (row[0] == "2" && known.Contains((row[2]!, row[3]!))) row[4] = "1";
    }
}
