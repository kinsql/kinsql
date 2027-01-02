using System.Data.Common;
using KinSQL.Core.Connections;
using Microsoft.Data.Sqlite;

namespace KinSQL.Provider.Sqlite;

internal sealed partial class SqliteSession
{
    private const string Rank = "kinsql_rank";

    /// <summary>By itself, SQLite only knows that A and a are the same letter, and not É and é.</summary>
    private static void AddRank(DbConnection connection) => ((SqliteConnection)connection).CreateFunction<string, string, int?>(Rank, static (name, text) =>
        name == text ? 0
        : name.Equals(text, StringComparison.OrdinalIgnoreCase) ? 1
        : name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 2
        : name.Contains(text, StringComparison.OrdinalIgnoreCase) ? 3 : null, isDeterministic: true);

    /// <remarks>The keys have no name here: if they were given one, it is only in the text of the table.</remarks>
    public override async Task<FoundPage> SearchAsync(string text, int offset, int limit, CancellationToken cancel = default)
    {
        try
        {
            return PageOf(await FindAsync(text, [], offset, limit, cancel), limit);
        }
        catch (SqliteException)
        {
            // A view of a table that is not there any more has no columns, and asking for them fails.
            return PageOf(await FindAsync(text, await BrokenAsync(cancel), offset, limit, cancel), limit);
        }
    }

    private Task<List<string?[]>> FindAsync(string text, List<string> broken, int offset, int limit, CancellationToken cancel) => ListAsync($"""
        WITH r AS (SELECT name, type = 'view' AS v FROM main.sqlite_schema WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite\_%' ESCAPE '\')
        SELECT k, n, 'main', o, v FROM (
          SELECT v AS k, name AS n, name AS o, v, {Rank}(name, @p0) AS rank FROM r
          UNION ALL SELECT 2, c.name, r.name, r.v, {Rank}(c.name, @p0)
          FROM (SELECT * FROM r WHERE name NOT IN ({string.Join(", ", broken.Select(name => Dialect.Literal(name, false, "TEXT")))})) r JOIN pragma_table_xinfo(r.name, 'main') c
          UNION ALL SELECT 6, name, tbl_name, 0, {Rank}(name, @p0) FROM main.sqlite_schema WHERE type = 'index' AND name NOT LIKE 'sqlite\_%' ESCAPE '\'
          UNION ALL SELECT {FoundNumber(StoredKind.Trigger)}, name, tbl_name, tbl_name COLLATE NOCASE IN (SELECT name FROM r WHERE v), {Rank}(name, @p0) FROM main.sqlite_schema WHERE type = 'trigger')
        WHERE rank IS NOT NULL ORDER BY rank, k, lower(n), n, o LIMIT {limit + 1} OFFSET {offset}
        """, [text], cancel);

    private async Task<List<string>> BrokenAsync(CancellationToken cancel)
    {
        var broken = new List<string>();
        foreach (var item in await ListObjectsAsync("main", cancel))
        {
            try
            {
                await ListAsync("SELECT 1 FROM pragma_table_xinfo(@p0, 'main')", [item.Name], cancel);
            }
            catch (SqliteException)
            {
                broken.Add(item.Name);
            }
        }
        return broken;
    }
}
