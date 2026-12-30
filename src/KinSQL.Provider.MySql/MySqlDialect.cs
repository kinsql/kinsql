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
