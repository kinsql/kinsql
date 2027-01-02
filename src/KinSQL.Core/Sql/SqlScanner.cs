namespace KinSQL.Core.Sql;

public enum TokenKind
{
    Space,
    Comment,
    /// <summary>A comment that the server runs, like /*! … */ in MySQL.</summary>
    ExecutableComment,
    String,
    /// <summary>A name between quotes.</summary>
    QuotedName,
    Word,
    Number,
    Semicolon,
    Symbol,
}

/// <summary>What changes from one database to another in how a text is read.</summary>
public sealed record SqlSyntax
{
    /// <summary>A backslash escapes the next character of any string.</summary>
    public bool BackslashEscapes { get; init; }
    /// <summary>A backslash escapes the next character of strings like E'…'.</summary>
    public bool EscapeStrings { get; init; }
    public bool DoubleQuotedStrings { get; init; }
    /// <summary>Strings like $$…$$ and $name$…$name$.</summary>
    public bool DollarStrings { get; init; }
    public bool Backticks { get; init; }
    public bool Brackets { get; init; }
    public bool HashComments { get; init; }
    /// <summary>Two dashes only start a comment if a space follows.</summary>
    public bool DashesNeedSpace { get; init; }
    public bool NestedComments { get; init; }
    public bool ExecutableComments { get; init; }
    /// <summary>A line of comment also ends with a carriage return.</summary>
    public bool ReturnEndsComment { get; init; }
    /// <summary>The word DELIMITER changes what separates statements, like in the client of MySQL.</summary>
    public bool Delimiter { get; init; }
    /// <summary>What the database itself puts in the place of a value: ?, or $ before a number.</summary>
    public char ValueMark { get; init; } = '?';
}

/// <summary>Goes over a text piece by piece, without copying it. It accepts any text, also a wrong one.</summary>
public ref struct SqlScanner(ReadOnlySpan<char> sql, SqlSyntax syntax)
{
    private readonly ReadOnlySpan<char> _sql = sql;
    private int _end;

    public TokenKind Kind { get; private set; }
    public int Start { get; private set; }
    /// <summary>The text ends before the string, name or comment does.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Where the current token ends. It can be changed to go on from another place.</summary>
    public int End
    {
        readonly get => _end;
        set => _end = value;
    }

    public readonly ReadOnlySpan<char> Text => _sql[Start.._end];

    public bool Next()
    {
        Start = _end;
        IsOpen = false;
        if (Start >= _sql.Length) return false;
        var c = _sql[Start];
        var next = At(Start + 1);
        if (IsSpace(c))
        {
            Kind = TokenKind.Space;
            for (_end++; _end < _sql.Length && IsSpace(_sql[_end]); _end++) { }
        }
        else if ((c == '#' && syntax.HashComments) || (c == '-' && next == '-' && (!syntax.DashesNeedSpace || At(Start + 2) <= ' ')))
        {
            Kind = TokenKind.Comment;
            var length = syntax.ReturnEndsComment ? _sql[Start..].IndexOfAny('\n', '\r') : _sql[Start..].IndexOf('\n');
            IsOpen = length < 0;
            _end = IsOpen ? _sql.Length : Start + length + 1;
        }
        else if (c == '/' && next == '*') Comment();
        else if (c == '\'') Quoted(TokenKind.String, Start + 1, '\'', syntax.BackslashEscapes);
        else if (c == '"') Quoted(syntax.DoubleQuotedStrings ? TokenKind.String : TokenKind.QuotedName, Start + 1, '"', syntax.DoubleQuotedStrings && syntax.BackslashEscapes);
        else if (c == '`' && syntax.Backticks) Quoted(TokenKind.QuotedName, Start + 1, '`', false);
        else if (c == '[' && syntax.Brackets) Quoted(TokenKind.QuotedName, Start + 1, ']', false);
        else if (c is 'e' or 'E' && next == '\'' && syntax.EscapeStrings) Quoted(TokenKind.String, Start + 2, '\'', true);
        else if (c == '$' && syntax.DollarStrings && DollarTag() is > 0 and var tag) DollarString(tag);
        else if (IsWordStart(c))
        {
            Kind = TokenKind.Word;
            for (_end++; _end < _sql.Length && IsWordPart(_sql[_end]); _end++) { }
        }
        else if (char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(next))) Number();
        else
        {
            Kind = c == ';' ? TokenKind.Semicolon : TokenKind.Symbol;
            _end = Start + 1;
        }
        return true;
    }

    private readonly char At(int index) => index < _sql.Length ? _sql[index] : '\0';

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f' or '\v';
    private static bool IsWordStart(char c) => char.IsAsciiLetter(c) || c == '_' || c >= 0x80;
    private static bool IsWordPart(char c) => IsWordStart(c) || char.IsAsciiDigit(c) || c == '$';

    private void Comment()
    {
        Kind = syntax.ExecutableComments && (At(Start + 2) == '!' || (At(Start + 2) == 'M' && At(Start + 3) == '!'))
            ? TokenKind.ExecutableComment : TokenKind.Comment;
        var depth = 1;
        for (_end = Start + 2; _end < _sql.Length; _end++)
        {
            if (_sql[_end] == '*' && At(_end + 1) == '/')
            {
                _end++;
                if (--depth > 0) continue;
                _end++;
                return;
            }
            if (syntax.NestedComments && _sql[_end] == '/' && At(_end + 1) == '*')
            {
                _end++;
                depth++;
            }
        }
        IsOpen = true;
    }

    private void Quoted(TokenKind kind, int from, char quote, bool backslash)
    {
        Kind = kind;
        for (_end = from; _end < _sql.Length; _end++)
        {
            if (_sql[_end] == '\\' && backslash) _end++;
            else if (_sql[_end] == quote)
            {
                _end++;
                if (At(_end) != quote || quote == ']') return;
            }
        }
        _end = _sql.Length;
        IsOpen = true;
    }

    /// <returns>The length of a mark like $$ or $name$, or zero if there is none.</returns>
    private readonly int DollarTag()
    {
        var i = Start + 1;
        if (i < _sql.Length && IsWordStart(_sql[i])) for (i++; i < _sql.Length && _sql[i] != '$' && IsWordPart(_sql[i]); i++) { }
        return At(i) == '$' ? i + 1 - Start : 0;
    }

    private void DollarString(int tag)
    {
        Kind = TokenKind.String;
        var length = _sql[(Start + tag)..].IndexOf(_sql.Slice(Start, tag));
        IsOpen = length < 0;
        _end = IsOpen ? _sql.Length : Start + tag + length + tag;
    }

    private void Number()
    {
        Kind = TokenKind.Number;
        for (_end = Start + 1; _end < _sql.Length; _end++)
        {
            var c = _sql[_end];
            if (c is '+' or '-' && _sql[_end - 1] is 'e' or 'E' && !_sql[Start.._end].StartsWith("0x", StringComparison.OrdinalIgnoreCase)) continue;
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_')) break;
        }
    }
}
