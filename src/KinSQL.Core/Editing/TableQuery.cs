using KinSQL.Core.Sql;

namespace KinSQL.Core.Editing;

/// <param name="Name">The column of the table, or null if it is an expression.</param>
/// <param name="IsStar">All the columns of the table.</param>
/// <param name="Header">The name that the result gives it.</param>
internal readonly record struct SelectedColumn(string? Name, bool IsQuoted, bool IsStar, string Header);

/// <summary>
/// A query whose rows are rows of one table: without joins, groups or anything that mixes them. In case of
/// doubt it is not one.
/// </summary>
internal sealed record TableQuery(string Schema, bool IsSchemaQuoted, string Table, bool IsTableQuoted, IReadOnlyList<SelectedColumn> Columns)
{
    private readonly record struct Token(TokenKind Kind, string Text)
    {
        public bool IsName => Kind is TokenKind.Word or TokenKind.QuotedName;
        public bool Is(string word) => Kind == TokenKind.Word && Text.Equals(word, StringComparison.OrdinalIgnoreCase);
        public bool Is(char symbol) => Kind == TokenKind.Symbol && Text[0] == symbol;
        public string Name => Kind == TokenKind.QuotedName ? SqlContext.Unquote(Text) : Text;
    }

    private static readonly HashSet<string> AfterTable = new(StringComparer.OrdinalIgnoreCase) { "where", "order", "limit", "offset", "fetch", "for", "use", "force", "ignore" };

    private static readonly HashSet<string> Mixes = new(StringComparer.OrdinalIgnoreCase)
        { "join", "straight_join", "group", "having", "union", "except", "intersect", "minus", "window", "distinct", "into", "procedure", "qualify" };

    /// <summary>Without parentheses they are functions or values, also if a column has that name.</summary>
    private static readonly HashSet<string> NotColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "null", "true", "false", "default", "unknown", "user", "current_user", "session_user", "system_user", "current_role", "current_catalog", "current_schema",
        "current_date", "current_time", "current_timestamp", "localtime", "localtimestamp", "utc_date", "utc_time", "utc_timestamp", "sysdate",
        "rowid", "oid", "_rowid_", "ctid", "all", "case", "interval", "binary",
    };

    public static TableQuery? Read(string sql, SqlSyntax syntax)
    {
        var tokens = new List<Token>();
        var scanner = new SqlScanner(sql, syntax);
        while (scanner.Next())
        {
            if (scanner.Kind == TokenKind.ExecutableComment || scanner.IsOpen && scanner.Kind != TokenKind.Comment) return null;
            if (scanner.Kind is TokenKind.Space or TokenKind.Comment or TokenKind.Semicolon) continue;
            tokens.Add(new(scanner.Kind, scanner.Text.ToString()));
        }
        if (tokens.Count < 4 || !tokens[0].Is("select")) return null;

        int depth = 0, from = -1, start = 1;
        var items = new List<Token[]>();
        for (var i = 1; i < tokens.Count; i++)
        {
            if (tokens[i].Is('(')) depth++;
            else if (tokens[i].Is(')')) depth--;
            if (depth != 0 || tokens[i].Kind is not (TokenKind.Word or TokenKind.Symbol)) continue;
            if (Mixes.Contains(tokens[i].Text)) return null;
            if (from >= 0) continue;
            if (!tokens[i].Is(',') && !tokens[i].Is("from")) continue;
            items.Add([.. tokens[start..i]]);
            start = i + 1;
            if (tokens[i].Is("from")) from = i;
        }
        if (from < 0 || depth != 0) return null;

        var at = from + 1;
        var names = new List<Token>();
        while (at < tokens.Count && tokens[at].IsName)
        {
            names.Add(tokens[at++]);
            if (at >= tokens.Count || !tokens[at].Is('.')) break;
            at++;
        }
        if (names.Count is not (1 or 2)) return null;
        if (at < tokens.Count && tokens[at].Is("as")) at++;
        if (at < tokens.Count && tokens[at].IsName && !AfterTable.Contains(tokens[at].Text)) at++;
        if (at < tokens.Count && !(tokens[at].Kind == TokenKind.Word && AfterTable.Contains(tokens[at].Text))) return null;

        var (schema, table) = names.Count == 2 ? (names[0], names[1]) : (default, names[0]);
        return new(schema.Text == null ? "" : schema.Name, schema.Kind == TokenKind.QuotedName, table.Name, table.Kind == TokenKind.QuotedName, items.ConvertAll(ReadColumn));
    }

    private static SelectedColumn ReadColumn(Token[] item)
    {
        var at = 0;
        while (at + 2 < item.Length && item[at].IsName && item[at + 1].Is('.')) at += 2;
        if (at >= item.Length) return default;
        if (item[at].Is('*') && at == item.Length - 1) return new(null, false, true, "");
        if (!item[at].IsName || (at == 0 && item[at].Kind == TokenKind.Word && NotColumns.Contains(item[at].Text))) return default;
        var rest = item.AsSpan(at + 1);
        if (rest is [var word, ..] && word.Is("as")) rest = rest[1..];
        if (rest.Length > 1 || (rest.Length == 1 && !rest[0].IsName && rest[0].Kind != TokenKind.String)) return default;
        var header = rest.Length == 0 ? item[at].Name : rest[0].Kind == TokenKind.String ? rest[0].Text[1..^1] : rest[0].Name;
        return new(item[at].Name, item[at].Kind == TokenKind.QuotedName, false, header);
    }
}
