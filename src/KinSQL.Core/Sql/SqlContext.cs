namespace KinSQL.Core.Sql;

public enum SqlPlace
{
    /// <summary>Inside a string, a comment or a number, where nothing can be suggested.</summary>
    Nothing,
    /// <summary>Where the name of a table goes.</summary>
    Table,
    /// <summary>After a name and a dot.</summary>
    Member,
    /// <summary>Anywhere else: columns, functions and words.</summary>
    Expression,
}

/// <param name="Schema">Empty if it was not written.</param>
public sealed record TableReference(string Schema, string Name, string Alias);

/// <summary>What is around the caret, to know what can be written there.</summary>
/// <param name="Start">Where the word that is being written starts.</param>
/// <param name="Prefix">What is written of that word, without quotes.</param>
/// <param name="Qualifier">The names before it, like a schema or a table. Only for <see cref="SqlPlace.Member"/>.</param>
/// <param name="Tables">The tables of the statement.</param>
public sealed record SqlContext(SqlPlace Place, int Start, string Prefix, IReadOnlyList<string> Qualifier, IReadOnlyList<TableReference> Tables)
{
    private readonly record struct Token(TokenKind Kind, string Text, int Start, int End)
    {
        public bool IsName => Kind is TokenKind.Word or TokenKind.QuotedName;
        public bool Is(string word) => Kind == TokenKind.Word && Text.Equals(word, StringComparison.OrdinalIgnoreCase);
        public bool IsSymbol(char symbol) => Kind == TokenKind.Symbol && Text[0] == symbol;
        public bool IsAny(ReadOnlySpan<string> words)
        {
            foreach (var word in words)
            {
                if (Is(word)) return true;
            }
            return false;
        }
    }

    /// <param name="sql">The text of one statement.</param>
    public static SqlContext Read(string sql, int caret, SqlSyntax syntax)
    {
        var tokens = new List<Token>();
        var scanner = new SqlScanner(sql, syntax);
        while (scanner.Next())
        {
            var inside = caret > scanner.Start && (caret < scanner.End || (caret == scanner.End && scanner.IsOpen));
            if (inside && scanner.Kind is TokenKind.String or TokenKind.Comment or TokenKind.ExecutableComment)
                return new(SqlPlace.Nothing, caret, "", [], []);
            if (scanner.Kind is TokenKind.Space or TokenKind.Comment or TokenKind.ExecutableComment) continue;
            tokens.Add(new(scanner.Kind, scanner.Text.ToString(), scanner.Start, scanner.End));
        }

        // What comes before the caret, without the word that is being written.
        var before = tokens.FindLastIndex(token => token.Start < caret) + 1;
        var (start, prefix) = (caret, "");
        if (before > 0 && tokens[before - 1] is { } current && current.End >= caret)
        {
            if (current.Kind == TokenKind.Number) return new(SqlPlace.Nothing, caret, "", [], []);
            if (current.IsName)
            {
                start = current.Start;
                prefix = current.Text[..(caret - current.Start)].TrimStart('"', '`', '[');
                before--;
            }
        }

        var tables = FindTables(tokens);
        var qualifier = new List<string>();
        var at = before;
        while (at >= 2 && tokens[at - 1].IsSymbol('.') && tokens[at - 2].IsName)
        {
            qualifier.Insert(0, Unquote(tokens[at - 2].Text));
            at -= 2;
        }
        if (qualifier.Count > 0) return new(SqlPlace.Member, start, prefix, qualifier, tables);
        return new(TableGoesAfter(tokens, before) ? SqlPlace.Table : SqlPlace.Expression, start, prefix, [], tables);
    }

    private static bool TableGoesAfter(List<Token> tokens, int before)
    {
        if (before == 0) return false;
        if (tokens[before - 1].IsAny(["from", "join", "into", "update", "table", "describe", "desc", "truncate"])) return true;
        if (!tokens[before - 1].IsSymbol(',')) return false;
        // A comma in the list of FROM. Between it and FROM there are only names.
        for (var i = before - 2; i >= 0; i--)
        {
            if (tokens[i].Is("from")) return true;
            if (tokens[i].IsAny(Clauses) || !(tokens[i].IsName || tokens[i].IsSymbol(',') || tokens[i].IsSymbol('.'))) return false;
        }
        return false;
    }

    // What can follow the name of a table and is not its alias.
    private static readonly string[] Clauses =
    [
        "where", "on", "using", "join", "inner", "left", "right", "full", "cross", "natural", "outer", "straight_join", "group", "order",
        "having", "limit", "offset", "fetch", "union", "except", "intersect", "window", "for", "set", "values", "select", "returning",
        "default", "force", "use", "ignore", "partition", "tablesample", "with", "into", "from", "lateral", "only", "if", "exists",
    ];

    private static List<TableReference> FindTables(List<Token> tokens)
    {
        var tables = new List<TableReference>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var isFrom = tokens[i].Is("from");
            if (!isFrom && !tokens[i].IsAny(["join", "update", "into"])) continue;
            do
            {
                i++;
                while (i < tokens.Count && tokens[i].IsAny(["only", "lateral", "ignore", "table"])) i++;
                if (i >= tokens.Count || !tokens[i].IsName || tokens[i].IsAny(Clauses)) break;
                var (schema, name) = ("", Unquote(tokens[i].Text));
                while (i + 2 < tokens.Count && tokens[i + 1].IsSymbol('.') && tokens[i + 2].IsName)
                {
                    (schema, name) = (name, Unquote(tokens[i + 2].Text));
                    i += 2;
                }
                // A function gives rows too, but its columns are not known.
                var isFunction = i + 1 < tokens.Count && tokens[i + 1].IsSymbol('(') && isFrom;
                var alias = "";
                var next = i + 1 < tokens.Count && tokens[i + 1].Is("as") ? i + 2 : i + 1;
                if (next < tokens.Count && tokens[next].IsName && !tokens[next].IsAny(Clauses))
                {
                    alias = Unquote(tokens[next].Text);
                    i = next;
                }
                if (!isFunction) tables.Add(new(schema, name, alias));
            }
            while (isFrom && i + 1 < tokens.Count && tokens[i + 1].IsSymbol(',') && ++i > 0);
            // The token that ended it can start another list.
            if (i < tokens.Count && tokens[i].IsAny(["from", "join", "update", "into"])) i--;
        }
        return tables;
    }

    public static string Unquote(string name) => name.Length < 2 ? name : name[0] switch
    {
        '"' => name[1..^1].Replace("\"\"", "\""),
        '`' => name[1..^1].Replace("``", "`"),
        '[' => name[1..^1],
        _ => name,
    };
}
