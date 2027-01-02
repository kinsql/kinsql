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
        // A unique index is a unique key. MariaDB hides REFERENTIAL_CONSTRAINTS and TABLE_CONSTRAINTS from an account that can only read, and not KEY_COLUMN_USAGE.
        var rows = await ListAsync($"""
            SELECT k, n, s, o, k = 1 FROM (
              SELECT IF(TABLE_TYPE LIKE '%VIEW%', 1, 0) AS k, {Named("TABLE_NAME")} AS n, {Named("TABLE_SCHEMA")} AS s, {Named("TABLE_NAME")} AS o
              FROM information_schema.TABLES WHERE TABLE_SCHEMA {NotOfTheSystem} AND {Has("TABLE_NAME")}
              UNION ALL SELECT 2, {Named("COLUMN_NAME")}, {Named("TABLE_SCHEMA")}, {Named("TABLE_NAME")}
              FROM information_schema.COLUMNS WHERE TABLE_SCHEMA {NotOfTheSystem} AND {Has("COLUMN_NAME")}
              UNION ALL SELECT CASE WHEN INDEX_NAME = 'PRIMARY' THEN 3 WHEN NON_UNIQUE = 0 THEN 4 ELSE 6 END, {Named("INDEX_NAME")}, {Named("TABLE_SCHEMA")}, {Named("TABLE_NAME")}
              FROM information_schema.STATISTICS WHERE TABLE_SCHEMA {NotOfTheSystem} AND SEQ_IN_INDEX = 1 AND {Has("INDEX_NAME")}
              UNION ALL SELECT 5, {Named("CONSTRAINT_NAME")}, {Named("TABLE_SCHEMA")}, {Named("TABLE_NAME")}
              FROM information_schema.KEY_COLUMN_USAGE WHERE TABLE_SCHEMA {NotOfTheSystem} AND REFERENCED_TABLE_NAME IS NOT NULL AND ORDINAL_POSITION = 1 AND {Has("CONSTRAINT_NAME")}) f
            ORDER BY CASE WHEN n = @p0 THEN 0 WHEN n COLLATE utf8mb4_general_ci = @p0 THEN 1 WHEN n COLLATE utf8mb4_general_ci LIKE @p2 THEN 2 ELSE 3 END,
              k, n COLLATE utf8mb4_general_ci, n, s, o LIMIT {limit + 1} OFFSET {offset}
            """, Wanted(text), cancel);
        await MarkViewsAsync(rows, cancel);
        return PageOf(rows, limit);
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
