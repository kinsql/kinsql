using System.Globalization;
using System.Numerics;
using KinSQL.Core.Sql;

namespace KinSQL.Provider.Sqlite;

public sealed class SqliteDialect : SqlDialect
{
    // Without a value they only show something. The ones that take a table are the second list.
    private static readonly HashSet<string> Pragmas =
    [
        "application_id", "collation_list", "compile_options", "data_version", "database_list", "encoding", "foreign_keys", "freelist_count",
        "function_list", "integrity_check", "journal_mode", "module_list", "page_count", "page_size", "pragma_list", "quick_check",
        "schema_version", "table_list", "user_version",
    ];

    private static readonly HashSet<string> TablePragmas =
    [
        "foreign_key_check", "foreign_key_list", "index_info", "index_list", "index_xinfo", "integrity_check", "quick_check",
        "table_info", "table_list", "table_xinfo",
    ];

    public static SqliteDialect Instance { get; } = new();

    public override SqlSyntax Syntax { get; } = new() { Backticks = true, Brackets = true };

    /// <summary>Its numbers have 8 bytes, and the rest of the digits would be lost in silence.</summary>
    public override ValueProblem? Check(ParameterValue value) => base.Check(value) ?? value.Value switch
    {
        BigInteger => ValueProblem.TooManyDigits,
        decimal number when !decimal.TryParse(ToDouble(number).ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var same) || same != number => ValueProblem.TooManyDigits,
        _ => null,
    };

    /// <summary>The closest one, like SQLite does with a number that is written in the text. A cast can give the next one.</summary>
    internal static double ToDouble(decimal number) => double.Parse(number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    protected override IReadOnlySet<string> Reads { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "select", "with", "values", "explain", "pragma",
    };

    public override IReadOnlyList<string> OwnKeywords { get; } =
        ["ATTACH", "AUTOINCREMENT", "CONFLICT", "DETACH", "GLOB", "INDEXED", "ISNULL", "MATCH", "NOTNULL", "PLAN", "PRAGMA", "QUERY", "REGEXP", "REINDEX", "STRICT", "VACUUM", "VIRTUAL", "WITHOUT"];

    protected override IReadOnlySet<string> Reserved { get; } = new HashSet<string>((
        "abort action after always analyze attach autoincrement before cascade cast collate column conflict constraint current_date current_time " +
        "current_timestamp database deferrable deferred detach do each end escape exclusive explain fail foreign generated glob if ignore immediate indexed " +
        "initially instead isnull key match materialized natural no nothing notnull null of offset others over partition plan pragma preceding primary query " +
        "raise range recursive references regexp reindex release rename replace restrict returning row rows savepoint temp temporary ties to transaction " +
        "trigger unbounded unique using vacuum virtual within without").Split(' '));

    public override IReadOnlyList<string> OwnFunctions { get; } =
    [
        "CHANGES", "DATE", "DATETIME", "GROUP_CONCAT", "HEX", "IFNULL", "IIF", "INSTR", "JSON", "JSON_EACH", "JSON_EXTRACT", "JULIANDAY",
        "LAST_INSERT_ROWID", "PRINTF", "QUOTE", "RANDOM", "STRFTIME", "TIME", "TOTAL", "TYPEOF", "UNIXEPOCH",
    ];

    public override string Like(string column, string pattern) => $@"{base.Like(column, pattern)} ESCAPE '\'";

    // The whole file is locked.
    public override string LockRows => "";

    private static bool Has(string type, ReadOnlySpan<string> words)
    {
        foreach (var word in words)
        {
            if (type.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // A column without type keeps what it is given, and there a number is more likely. But not if it would change, like 007.
    protected override bool IsNumeric(string type, string text) => !Has(type, ["CHAR", "CLOB", "TEXT", "BLOB"]) && IsKept(text);

    private static bool IsKept(string text)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (long.TryParse(text, culture, out var whole)) return whole.ToString(culture) == text;
        return double.TryParse(text, culture, out var real) && real.ToString("R", culture) is var shown && (shown == text || shown + ".0" == text);
    }

    // A column of bytes can also have texts.
    public override bool IsBinary(string type, string value) => Has(type, ["BLOB"]) && value.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
    protected override string BytesLiteral(ReadOnlySpan<char> hex) => $"X'{hex}'";

    // A text ends at a zero character.
    protected override string TextLiteral(string text) =>
        text.Contains('\0') ? $"CAST(X'{Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(text))}' AS TEXT)" : base.TextLiteral(text);

    public override string Quote(string name) => $"\"{name.Replace("\"", "\"\"")}\"";

    protected override Refusal? RefuseToRead(IReadOnlyList<string> words)
    {
        if (words[0] == "pragma" || HasSequence(words, "explain", "pragma"))
        {
            var value = words.ToList().FindIndex(word => word is "=" or "(");
            var name = words[(value < 0 ? words.Count : value) - 1];
            var allowed = value < 0 ? Pragmas.Contains(name) || TablePragmas.Contains(name) : words[value] == "(" && TablePragmas.Contains(name);
            if (!allowed) return new(RefusalReason.NotARead, $"PRAGMA {name}".Trim());
        }
        return words.Contains("load_extension") ? new(RefusalReason.HasEffects, "load_extension") : null;
    }
}
