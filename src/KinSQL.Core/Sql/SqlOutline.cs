namespace KinSQL.Core.Sql;

/// <summary>
/// Where the statements of a text are, and the strings and comments with several lines. With
/// it a part of the text can be read without starting from the beginning.
/// </summary>
public sealed class SqlOutline
{
    private readonly record struct LongToken(int Start, int End, TokenKind Kind);

    private readonly List<Statement> _statements;
    private readonly List<LongToken> _long;

    private SqlOutline(List<Statement> statements, List<LongToken> longTokens) => (_statements, _long) = (statements, longTokens);

    public static SqlOutline Empty { get; } = new([], []);

    public IReadOnlyList<Statement> Statements => _statements;

    public static SqlOutline Read(ReadOnlySpan<char> sql, SqlSyntax syntax)
    {
        var tokens = new List<LongToken>();
        var scanner = new SqlScanner(sql, syntax);
        while (scanner.Next())
        {
            if (scanner.Kind is TokenKind.String or TokenKind.Comment or TokenKind.ExecutableComment or TokenKind.QuotedName &&
                scanner.Text.TrimEnd('\n').Contains('\n')) tokens.Add(new(scanner.Start, scanner.End, scanner.Kind));
        }
        return new(SqlScript.Split(sql, syntax), tokens);
    }

    /// <summary>Follows a change of the text, until it is read again.</summary>
    public void Move(int offset, int removed, int inserted)
    {
        var end = offset + removed;
        var by = inserted - removed;
        for (var i = _statements.Count - 1; i >= 0 && _statements[i].End >= offset; i--)
        {
            var (from, to) = Moved(_statements[i].Start, _statements[i].End);
            _statements[i] = new(from, to - from);
        }
        for (var i = _long.Count - 1; i >= 0 && _long[i].End >= offset; i--)
        {
            var (from, to) = Moved(_long[i].Start, _long[i].End);
            _long[i] = _long[i] with { Start = from, End = to };
        }

        (int, int) Moved(int from, int to)
        {
            // What is written just before something does not belong to it.
            from = from >= end ? from + by : Math.Min(from, offset);
            to = to >= end ? to + by : offset;
            return (from, Math.Max(from, to));
        }
    }

    /// <summary>Whether something that started before a position goes on after it.</summary>
    public bool Covers(int position, out int end, out TokenKind kind)
    {
        int low = 0, high = _long.Count - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var token = _long[middle];
            if (token.End <= position) low = middle + 1;
            else if (token.Start >= position) high = middle - 1;
            else
            {
                (end, kind) = (token.End, token.Kind);
                return true;
            }
        }
        (end, kind) = (position, TokenKind.Space);
        return false;
    }

    public Statement? At(int caret) => SqlScript.At(_statements, caret);
}
