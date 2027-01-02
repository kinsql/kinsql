using System.Text;

namespace KinSQL.Core.Sql;

/// <summary>What is done with the words of SQL.</summary>
public enum WordCase { Upper, Lower, AsWritten }

/// <summary>
/// Puts each clause of a statement in its line. It only moves spaces and changes the case of the words of SQL:
/// if anything else would change, the text is left as it was.
/// </summary>
public static class SqlFormatter
{
    // They start a line.
    private static readonly HashSet<string> Clauses = new(StringComparer.OrdinalIgnoreCase)
    {
        "select", "from", "where", "having", "limit", "offset", "union", "intersect", "except", "values", "set", "returning", "window", "with",
        "insert", "update", "delete", "group", "order", "fetch", "for",
    };
    private static readonly HashSet<string> Joins = new(StringComparer.OrdinalIgnoreCase) { "join", "left", "right", "inner", "full", "cross", "natural", "straight_join" };

    // What follows them goes under them, one in each line if there are several.
    private static readonly HashSet<string> Lists = new(StringComparer.OrdinalIgnoreCase) { "select", "set", "returning" };

    // Only the words that build a statement change their case. Others, like STATUS or USER, are often the names of tables,
    // and in MySQL on Linux another case is another table.
    private static readonly HashSet<string> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        "select", "from", "where", "and", "or", "not", "in", "is", "null", "like", "ilike", "between", "exists", "as", "on", "using", "join", "inner", "left", "right", "full", "outer", "cross",
        "natural", "straight_join", "group", "by", "order", "asc", "desc", "nulls", "having", "limit", "offset", "fetch", "union", "intersect", "except", "all", "any", "distinct", "case", "when", "then",
        "else", "end", "insert", "into", "values", "update", "set", "delete", "returning", "with", "recursive", "over", "partition", "window", "for", "true", "false", "interval", "lateral", "conflict", "duplicate", "do", "nothing",
    };
    private static readonly HashSet<string> BeforeName = new(StringComparer.OrdinalIgnoreCase) { "from", "join", "into", "update", "as" };

    private static bool ChangesCase(Piece before, Piece piece, Piece next) => piece.IsIn(Words) && !before.IsSymbol('.') && !next.IsSymbol('.') &&
        // There can only be a name after them, but for these.
        (!before.IsIn(BeforeName) || piece.Is("select") || piece.Is("lateral") || piece.Is("set"));

    private static readonly HashSet<string> Statements = new(StringComparer.OrdinalIgnoreCase) { "select", "with", "insert", "update", "delete", "values", "replace", "explain" };

    public static string Format(string sql, SqlDialect dialect, int indent = 2, WordCase words = WordCase.Upper)
    {
        var result = new StringBuilder();
        var end = 0;
        foreach (var statement in SqlScript.Split(sql, dialect.Syntax))
        {
            // Comments and separators between statements stay as they are.
            result.Append(sql, end, statement.Start - end);
            var text = statement.In(sql);
            var formatted = FormatOne(text, dialect, indent, words);
            result.Append(IsSame(text, formatted, dialect) ? formatted : text);
            end = statement.End;
        }
        return result.Append(sql, end, sql.Length - end).ToString();
    }

    /// <param name="IsApart">There was a space before it.</param>
    private readonly record struct Piece(TokenKind Kind, string Text, bool IsApart = false)
    {
        public bool Is(string word) => Kind == TokenKind.Word && Text.Equals(word, StringComparison.OrdinalIgnoreCase);
        public bool IsSymbol(char symbol) => Kind == TokenKind.Symbol && Text[0] == symbol;
        public bool IsIn(HashSet<string> set) => Kind == TokenKind.Word && set.Contains(Text);
    }

    private static List<Piece> Read(string sql, SqlDialect dialect)
    {
        var pieces = new List<Piece>();
        var isApart = false;
        var scanner = new SqlScanner(sql, dialect.Syntax);
        while (scanner.Next())
        {
            // A parameter can have the name of a word of SQL, like :from, and :From is another one.
            var isName = scanner.Kind == TokenKind.Word && !isApart && pieces.Count > 0 && pieces[^1].IsSymbol(':') && !(pieces.Count > 1 && pieces[^2].IsSymbol(':'));
            if (scanner.Kind != TokenKind.Space) pieces.Add(new(isName ? TokenKind.QuotedName : scanner.Kind, scanner.Kind == TokenKind.Comment ? scanner.Text.ToString().TrimEnd() : scanner.Text.ToString(), isApart));
            isApart = scanner.Kind == TokenKind.Space;
        }
        return pieces;
    }

    private static bool IsSame(string before, string after, SqlDialect dialect) =>
        Read(before, dialect).Select(Plain).SequenceEqual(Read(after, dialect).Select(Plain));

    private static string Plain(Piece piece) => piece.Kind == TokenKind.Word ? piece.Text.ToLowerInvariant() : piece.Text;

    private sealed class Level(int indent, bool isQuery)
    {
        public int Indent { get; } = indent;
        public bool IsQuery { get; } = isQuery;
        public bool IsList { get; set; }
        public bool IsBetween { get; set; }
        public int Cases { get; set; }
    }

    private static string FormatOne(string sql, SqlDialect dialect, int size, WordCase words)
    {
        var pieces = Read(sql, dialect);
        // The definition of a table or of a routine has other rules, and whoever wrote it knows them.
        if (pieces.Count == 0 || pieces.Find(piece => piece.Kind is not (TokenKind.Comment or TokenKind.ExecutableComment)) is var first && !first.IsIn(Statements) && !first.IsSymbol('(')) return sql;
        var text = new StringBuilder();
        var levels = new Stack<Level>([new Level(0, true)]);
        var isStart = true;
        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            var before = i > 0 ? pieces[i - 1] : default;
            var next = i + 1 < pieces.Count ? pieces[i + 1] : default;
            var level = levels.Peek();
            if (piece.Kind == TokenKind.Comment)
            {
                var isLine = !piece.Text.StartsWith("/*");
                if (!isStart) text.Append(' ');
                text.Append(piece.Text);
                if (isLine) NewLine(level.Indent + (level.IsList ? 1 : 0));
                else isStart = false;
                continue;
            }
            var startsClause = level.IsQuery && level.Cases == 0 && i > 0 && StartsClause(pieces, i);
            if (startsClause)
            {
                level.IsList = false;
                NewLine(level.Indent);
            }
            else if (level.IsQuery && level.Cases == 0 && piece.Is("and") && level.IsBetween) level.IsBetween = false;
            else if (level.IsQuery && level.Cases == 0 && (piece.Is("and") || piece.Is("or"))) NewLine(level.Indent + 1);

            if (piece.IsSymbol(')') && levels.Count > 1)
            {
                levels.Pop();
                if (level.IsQuery) NewLine(levels.Peek().Indent + (levels.Peek().IsList ? 1 : 0));
                Write(before, piece, next, false);
                continue;
            }
            Write(before, piece, next, !isStart && NeedsSpace(before, piece, i > 1 ? pieces[i - 2] : default, dialect));

            if (piece.Is("case")) level.Cases++;
            else if (piece.Is("end") && level.Cases > 0) level.Cases--;
            else if (piece.Is("between")) level.IsBetween = true;
            else if (piece.IsSymbol('('))
            {
                var isQuery = next.Is("select") || next.Is("with");
                levels.Push(new Level(level.Indent + (level.IsList ? 1 : 0) + (isQuery ? 1 : 0), isQuery));
                if (isQuery) NewLine(levels.Peek().Indent);
            }
            else if (piece.IsSymbol(',') && level.IsList) NewLine(level.Indent + 1);
            else if (level.IsQuery && piece.IsIn(Lists) && (i == 0 || startsClause || isStart || before.IsSymbol('(') || before.Is("all")) && !before.Is("on"))
            {
                if (next.Is("distinct") || next.Is("all"))
                {
                    Write(piece, next, default, true);
                    i++;
                }
                // A short list stays in its line.
                if (HasSeveral(pieces, i + 1))
                {
                    level.IsList = true;
                    NewLine(level.Indent + 1);
                }
            }
        }
        return text.ToString().TrimEnd();

        void Write(Piece before, Piece piece, Piece next, bool space)
        {
            if (space) text.Append(' ');
            text.Append(!ChangesCase(before, piece, next) ? piece.Text : words switch
            {
                WordCase.Upper => piece.Text.ToUpperInvariant(),
                WordCase.Lower => piece.Text.ToLowerInvariant(),
                _ => piece.Text,
            });
            isStart = false;
        }

        void NewLine(int depth)
        {
            if (text.Length == 0) return;
            while (text.Length > 0 && text[^1] == ' ') text.Length--;
            if (text.Length > 0 && text[^1] != '\n') text.Append('\n');
            text.Append(' ', depth * size);
            isStart = true;
        }
    }

    private static bool StartsClause(List<Piece> pieces, int at)
    {
        var (before, piece) = (pieces[at - 1], pieces[at]);
        var next = at + 1 < pieces.Count ? pieces[at + 1] : default;
        if (before.IsSymbol('.') || before.IsSymbol('(')) return false;
        if (piece.IsIn(Joins))
        {
            // LEFT and RIGHT are also functions, and only the first word of LEFT OUTER JOIN starts a line.
            return !next.IsSymbol('(') && !before.IsIn(Joins) && !before.Is("outer") && !(before.IsSymbol(',') || before.Is("select"));
        }
        if (!piece.IsIn(Clauses)) return false;
        if (piece.Is("group") || piece.Is("order")) return next.Is("by");
        if (piece.Is("update") || piece.Is("delete")) return !(before.Is("on") || before.Is("for") || before.Is("key"));
        if (piece.Is("from")) return !(before.Is("distinct") || before.Is("delete"));
        if (piece.Is("for")) return next.Is("update") || next.Is("share");
        if (piece.Is("set")) return !before.Is("on");
        if (piece.Is("select")) return !before.Is("all");
        // They are also functions or parts of other clauses.
        return !(piece.Is("values") && next.IsSymbol('(') && before.IsSymbol('=')) && !(piece.Is("with") && at > 0 && !before.Is("explain"));
    }

    /// <summary>Whether a list has more than one thing, before the next clause.</summary>
    private static bool HasSeveral(List<Piece> pieces, int from)
    {
        var depth = 0;
        for (var i = from; i < pieces.Count; i++)
        {
            if (pieces[i].IsSymbol('(')) depth++;
            else if (pieces[i].IsSymbol(')') && --depth < 0) return false;
            else if (depth == 0 && pieces[i].IsSymbol(',')) return true;
            else if (depth == 0 && i > from && StartsClause(pieces, i)) return false;
        }
        return false;
    }

    private static bool NeedsSpace(Piece before, Piece piece, Piece earlier, SqlDialect dialect)
    {
        if (piece.IsSymbol(',') || piece.IsSymbol('.') || piece.IsSymbol(')') || piece.IsSymbol(']') || before.IsSymbol('(') || before.IsSymbol('.') || before.IsSymbol('[')) return false;
        if (piece.IsSymbol('[')) return false;
        if (piece.IsSymbol('(')) return before.Kind is not (TokenKind.Word or TokenKind.QuotedName) || (before.Kind == TokenKind.Word && IsFollowedBySpace(before.Text));
        // Operators can have several characters, like >= or ->>.
        if (before.Kind == TokenKind.Symbol && piece.Kind == TokenKind.Symbol) return piece.IsApart || !(IsOperator(before.Text[0]) && IsOperator(piece.Text[0]));
        // ::text, :name, @variable and a sign.
        if (before.IsSymbol(':') || piece.IsSymbol(':') || before.IsSymbol('@') || before.IsSymbol('$')) return piece.IsApart;
        if (before.IsSymbol('-') || before.IsSymbol('+')) return piece.IsApart || earlier.Kind is TokenKind.Number or TokenKind.String or TokenKind.QuotedName || earlier.IsSymbol(')') || (earlier.Kind == TokenKind.Word && !dialect.IsKeyword(earlier.Text));
        return true;
    }

    private static bool IsOperator(char c) => c is '<' or '>' or '=' or '!' or '|' or '&' or ':' or '-' or '~' or '#' or '@' or '?' or '^' or '%' or '*' or '/' or '+';

    private static readonly HashSet<string> Spaced = new(StringComparer.OrdinalIgnoreCase)
    {
        "in", "and", "or", "not", "on", "from", "where", "as", "values", "exists", "select", "over", "using", "join", "when", "then", "else", "by", "like", "between", "is", "any", "all", "into", "set", "union", "limit", "having", "with", "filter", "within",
    };

    private static bool IsFollowedBySpace(string word) => Spaced.Contains(word);
}
