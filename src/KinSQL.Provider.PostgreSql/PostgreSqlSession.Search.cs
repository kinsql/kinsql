using KinSQL.Core.Connections;

namespace KinSQL.Provider.PostgreSql;

internal sealed partial class PostgreSqlSession
{
    private const string NotOfTheSystem = "n.nspname !~ '^pg_' AND n.nspname <> 'information_schema'";

    private string? _letters;

    /// <summary>In a database with the collation C, É and é would be different letters. Almost every server also has the rules of Unicode.</summary>
    private async Task<string> LettersAsync(CancellationToken cancel) => _letters ??= await ListAsync(
        "SELECT 1 FROM pg_catalog.pg_collation c WHERE c.collname = 'und-x-icu' AND pg_catalog.pg_collation_is_visible(c.oid)", [], cancel) is [] ? "\"default\"" : "\"und-x-icu\"";

    public override async Task<FoundPage> SearchAsync(string text, int offset, int limit, CancellationToken cancel = default)
    {
        var letters = $"COLLATE {await LettersAsync(cancel)}";
        // A partition is a part of its table, and has the same columns. The index of a key has its name, so it is not said twice.
        return PageOf(await ListAsync($"""
            WITH r AS (
              SELECT c.oid, c.relname::text AS o, n.nspname::text AS s, CASE WHEN c.relkind IN ('v', 'm') THEN 1 ELSE 0 END AS v
              FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
              WHERE c.relkind IN ('r', 'p', 'v', 'm', 'f') AND NOT c.relispartition AND {NotOfTheSystem}
            ), f AS (
              SELECT v AS k, o AS n, s, o, v, 0::oid AS x FROM r WHERE o {letters} ILIKE @p1
              UNION ALL SELECT 2, a.attname::text, s, o, v, 0 FROM r JOIN pg_catalog.pg_attribute a ON a.attrelid = r.oid AND a.attnum > 0 AND NOT a.attisdropped
              WHERE a.attname::text {letters} ILIKE @p1
              UNION ALL SELECT CASE k.contype WHEN 'p' THEN 3 WHEN 'u' THEN 4 ELSE 5 END, k.conname::text, s, o, v, 0
              FROM r JOIN pg_catalog.pg_constraint k ON k.conrelid = r.oid AND k.contype IN ('p', 'u', 'f') WHERE k.conname::text {letters} ILIKE @p1
              UNION ALL SELECT 6, i.relname::text, s, o, v, 0 FROM r JOIN pg_catalog.pg_index x ON x.indrelid = r.oid JOIN pg_catalog.pg_class i ON i.oid = x.indexrelid
              WHERE i.relname::text {letters} ILIKE @p1 AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint k WHERE k.conindid = i.oid AND k.contype IN ('p', 'u'))
              UNION ALL SELECT {FoundNumber(StoredKind.Trigger)}, t.tgname::text, n.nspname::text, c.relname::text, CASE WHEN c.relkind = 'v' THEN 1 ELSE 0 END, 0
              {FromTable} JOIN pg_catalog.pg_trigger t ON t.tgrelid = c.oid WHERE {NotOfTheSystem} AND {OwnTrigger} AND t.tgname::text {letters} ILIKE @p1
              UNION ALL SELECT {FoundNumber(StoredKind.Sequence)}, c.relname::text, n.nspname::text, c.relname::text, 0, 0 {FromTable} WHERE c.relkind = 'S' AND {NotOfTheSystem} AND c.relname::text {letters} ILIKE @p1
              UNION ALL SELECT CASE p.prokind WHEN 'p' THEN {FoundNumber(StoredKind.Procedure)} WHEN 'a' THEN {FoundNumber(StoredKind.Aggregate)} WHEN 'w' THEN {FoundNumber(StoredKind.WindowFunction)} ELSE {FoundNumber(StoredKind.Function)} END,
                p.proname::text, n.nspname::text, p.proname::text, 0, p.oid {FromRoutine} WHERE {NotOfTheSystem} AND p.proname::text {letters} ILIKE @p1 AND {OwnRoutine}
            )
            SELECT k, n, s, o, v, (SELECT pg_catalog.oidvectortypes(p.proargtypes) FROM pg_catalog.pg_proc p WHERE p.oid = x) FROM f
            ORDER BY CASE WHEN n = @p0 THEN 0 WHEN lower(n {letters}) = lower(@p0 {letters}) THEN 1 WHEN n {letters} ILIKE @p2 THEN 2 ELSE 3 END,
              k, lower(n {letters}) COLLATE "C", n COLLATE "C", s COLLATE "C", o COLLATE "C", x LIMIT {limit + 1} OFFSET {offset}
            """, Wanted(text), cancel), limit);
    }
}
