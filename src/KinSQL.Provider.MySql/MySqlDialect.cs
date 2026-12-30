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
        return null;
    }
}
