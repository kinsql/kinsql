using KinSQL.Core.Sql;

namespace KinSQL.Provider.MySql;

public sealed class MySqlDialect : SqlDialect
{
    private static readonly SqlSyntax PlainBackslash = new()
    {
        DoubleQuotedStrings = true,
        Backticks = true,
        HashComments = true,
        DashesNeedSpace = true,
        ExecutableComments = true,
        Delimiter = true,
    };

    public static MySqlDialect Instance { get; } = new();

    public override SqlSyntax Syntax { get; } = PlainBackslash with { BackslashEscapes = true };

    protected override IReadOnlySet<string> Reads { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "select", "show", "describe", "desc", "explain", "with", "table", "values",
    };

    public override IReadOnlyList<string> OwnKeywords { get; } =
    [
        "AUTO_INCREMENT", "BINARY", "CALL", "CHANGE", "CHARACTER", "CONVERT", "DATABASES", "DELAYED", "DIV", "DUPLICATE", "ENGINE", "FORCE",
        "FULLTEXT", "IGNORE", "INTERVAL", "KEYS", "KILL", "LOCK", "MATCH", "MOD", "MODIFY", "OPTIMIZE", "OUTFILE", "PROCESSLIST", "RANK", "READ",
        "REGEXP", "RLIKE", "SEPARATOR", "SPATIAL", "STATUS", "STRAIGHT_JOIN", "TABLES", "UNLOCK", "UNSIGNED", "USE", "VARIABLES", "WRITE", "XOR", "ZEROFILL",
    ];

    protected override IReadOnlySet<string> Reserved { get; } = new HashSet<string>((
        "accessible asensitive before bigint blob both cascade char character collate column condition constraint continue convert cube cume_dist current_date " +
        "current_role current_time current_timestamp current_user cursor database databases day_hour day_microsecond day_minute day_second dec decimal declare " +
        "default delayed dense_rank describe deterministic distinctrow do_domain_ids double dual each elseif empty enclosed escaped exit false fetch " +
        "first_value float float4 float8 foreign fulltext function generated get grant grouping groups high_priority hour_microsecond hour_minute hour_second " +
        "if ignore ignore_domain_ids infile inout insensitive int int1 int2 int3 int4 int8 integer io_after_gtids io_before_gtids iterate json_table key keys " +
        "lag last_value lateral lead leading leave linear lines load localtime localtimestamp lock long longblob longtext loop low_priority master_bind " +
        "master_ssl_verify_server_cert maxvalue mediumblob mediumint mediumtext middleint minute_microsecond minute_second mod modifies no_write_to_binlog " +
        "nth_value ntile numeric of offset optimize optimizer_costs option optionally out outer outfile over page_checksum parse_vcol_expr partition " +
        "percent_rank position precision procedure purge range rank read read_write reads real recursive ref_system_id regexp release rename repeat replace " +
        "require resignal restrict return returning revoke rlike row row_number rows schema schemas second_microsecond sensitive separator show signal smallint " +
        "spatial specific sql sql_big_result sql_calc_found_rows sql_small_result sqlexception sqlstate sqlwarning ssl starting stats_auto_recalc " +
        "stats_persistent stats_sample_pages stored straight_join system terminated tinyblob tinyint tinytext to trailing trigger true undo unlock unsigned " +
        "usage use utc_date utc_time utc_timestamp varbinary varchar varcharacter varying virtual while window write xor year_month zerofill").Split(' '));

    public override IReadOnlyList<string> OwnFunctions { get; } =
    [
        "CONCAT_WS", "CURDATE", "DATE", "DATEDIFF", "DATE_ADD", "DATE_FORMAT", "DATE_SUB", "FIND_IN_SET", "FROM_UNIXTIME", "GREATEST",
        "GROUP_CONCAT", "HEX", "IFNULL", "INSTR", "JSON_EXTRACT", "JSON_UNQUOTE", "LAST_INSERT_ID", "LEAST", "LOCATE", "LPAD", "MD5", "NOW",
        "RAND", "SHA2", "STR_TO_DATE", "SUBSTRING_INDEX", "TIMESTAMPDIFF", "UNHEX", "UNIX_TIMESTAMP", "UUID", "YEAR",
    ];

    private static readonly HashSet<string> Committing =
    [
        "create", "alter", "drop", "rename", "truncate", "grant", "revoke", "analyze", "optimize", "repair", "check", "checksum", "cache", "flush",
        "reset", "install", "uninstall", "change", "start", "stop", "begin", "load", "purge", "shutdown", "import", "clone", "restart",
    ];

    protected override bool Commits(IReadOnlyList<string> words) =>
        Committing.Contains(words[0])
            ? !(words[0] is "create" or "drop" && words.Count > 1 && words[1] == "temporary")
            // SET PASSWORD
            : words[0] == "set" && words.Contains("password");

    // The locks of LOCK TABLES end when the next transaction starts, so they would protect nothing.
    protected override bool IsNotFollowed(IReadOnlyList<string> words) => words[0] is "lock" or "unlock" or "delimiter";

    // How a transaction was started cannot be changed, and there is nothing else that refuses what a function writes.
    public override bool GuardsReadsInTransactions => false;

    public override string DefaultRow => "() VALUES ()";

    private static bool StartsWithAny(string type, ReadOnlySpan<string> words)
    {
        foreach (var word in words)
        {
            if (type.StartsWith(word, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // Compared with a text, a number of MySQL turns into a floating one, and two different keys could look the same.
    protected override bool IsNumeric(string type, string text) =>
        StartsWithAny(type, ["tinyint", "smallint", "mediumint", "int", "bigint", "decimal", "numeric", "float", "double", "real", "year", "bit"]);

    public override string? KeyLiteral(string text, bool isBinary, string from, string to, bool isReferred)
    {
        // It is shown with fewer digits than it has.
        if (StartsWithAny(from, ["float"]) || StartsWithAny(to, ["float"])) return null;
        // When the clock goes back, two moments are written in the same way.
        if (StartsWithAny(from, ["timestamp"])) return null;
        // The key compares their numbers, and here there are only their names.
        if (StartsWithAny(from, ["enum", "set"]) && from != to) return null;
        // The server would convert one of them, and values that are different could look the same.
        if (IsNumeric(from, text) != IsNumeric(to, text)) return null;
        return Literal(text, isBinary, to);
    }

    public override bool IsBinary(string type, string value) =>
        StartsWithAny(type, ["binary", "varbinary", "blob", "tinyblob", "mediumblob", "longblob", "point", "linestring", "polygon", "multi", "geom", "vector"]);

    protected override string BytesLiteral(ReadOnlySpan<char> hex) => $"X'{hex}'";
    protected override string TextLiteral(string text) => $"'{text.Replace(@"\", @"\\").Replace("'", "''")}'";

    public override string Quote(string name) => $"`{name.Replace("`", "``")}`";

    /// <summary>
    /// Whether a backslash escapes a quote depends on a mode of the server. Reading the text in
    /// both ways leaves nothing hidden inside quotes.
    /// </summary>
    public override Refusal? RefuseToRead(string sql) => RefuseToRead(sql, Syntax) ?? RefuseToRead(sql, PlainBackslash);

    // KILL, SET GLOBAL, GRANT or a COMMIT are refused by their first word.
    protected override Refusal? RefuseToRead(IReadOnlyList<string> words)
    {
        if (words.Contains("outfile") || words.Contains("dumpfile")) return new(RefusalReason.WritesFile);
        if (HasSequence(words, "for", "update") || HasSequence(words, "for", "share") || HasSequence(words, "lock", "in", "share", "mode"))
            return new(RefusalReason.LocksRows);
        // They stay in the connection.
        if (words.FirstOrDefault(word => word is "get_lock" or "release_lock" or "release_all_locks") is { } name) return new(RefusalReason.HasEffects, name);
        // Inside a transaction that can write, the server would not refuse it.
        if (words[0] == "with")
        {
            for (var i = 1; i < words.Count; i++)
            {
                // There are functions with the last two names.
                if (words[i] is "update" or "delete" || (words[i] is "insert" or "replace" && (i + 1 == words.Count || words[i + 1] != "(")))
                    return new(RefusalReason.NotARead, $"WITH … {words[i].ToUpperInvariant()}");
            }
        }
        return null;
    }
}
