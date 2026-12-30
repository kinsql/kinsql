namespace KinSQL.Core.Sql;

public enum RefusalReason
{
    Empty,
    SeveralStatements,
    /// <summary>Its first word is not one that reads.</summary>
    NotARead,
    ControlCharacters,
    ExecutableComment,
    WritesFile,
    LocksRows,
    /// <summary>It calls something that changes the server and not a table.</summary>
    HasEffects,
}

/// <param name="Word">The word that is not allowed, or empty.</param>
public readonly record struct Refusal(RefusalReason Reason, string Word = "");

/// <summary>How a database reads and writes SQL.</summary>
public abstract class SqlDialect
{
    public abstract SqlSyntax Syntax { get; }

    /// <summary>Words that start a statement that only reads.</summary>
    protected abstract IReadOnlySet<string> Reads { get; }

    /// <summary>Words and functions that only this database has.</summary>
    public virtual IReadOnlyList<string> OwnKeywords => [];
    public virtual IReadOnlyList<string> OwnFunctions => [];

    public abstract string Quote(string name);

    /// <summary>The name as it has to be written: with quotes only if it needs them.</summary>
    public string Write(string name) =>
        name.Length > 0 && (char.IsAsciiLetterLower(name[0]) || name[0] == '_') && !name.AsSpan().ContainsAnyExcept(PlainCharacters) && !IsKeyword(name)
            ? name : Quote(name);

    // Upper case letters are not here because PostgreSQL would change them.
    private static readonly System.Buffers.SearchValues<char> PlainCharacters = System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyz0123456789_");

    private HashSet<string>? _keywords;

    public bool IsKeyword(ReadOnlySpan<char> word)
    {
        _keywords ??= new HashSet<string>([.. SqlWords.Keywords, .. OwnKeywords], StringComparer.OrdinalIgnoreCase);
        return _keywords.GetAlternateLookup<ReadOnlySpan<char>>().Contains(word);
    }

    /// <summary>
    /// Decides whether a text may be sent in a read-only transaction. The server refuses changes to
    /// tables there, but not everything else. So only one statement is accepted, it has to start
    /// with a word that reads, and it may not have what the server lets through.
    /// </summary>
    /// <returns>Why the text is refused, or null if it may run.</returns>
    public virtual Refusal? RefuseToRead(string sql) => RefuseToRead(sql, Syntax);

    protected Refusal? RefuseToRead(string sql, SqlSyntax syntax)
    {
        foreach (var c in sql)
        {
            // The server takes some of these as spaces, which could move where a comment starts.
            if (char.IsControl(c) && c is not ('\t' or '\n' or '\r')) return new(RefusalReason.ControlCharacters);
        }
        var scanner = new SqlScanner(sql, syntax);
        var words = new List<string>();
        var ended = false;
        while (scanner.Next())
        {
            switch (scanner.Kind)
            {
                case TokenKind.Space or TokenKind.Comment: continue;
                case TokenKind.ExecutableComment: return new(RefusalReason.ExecutableComment);
                case TokenKind.Semicolon: ended |= words.Count > 0; continue;
            }
            if (ended) return new(RefusalReason.SeveralStatements);
            if (words.Count == 0 && scanner.Kind == TokenKind.Symbol && scanner.Text is "(") continue;
            if (words.Count == 0 && (scanner.Kind != TokenKind.Word || !Reads.Contains(scanner.Text.ToString())))
                return new(RefusalReason.NotARead, scanner.Kind == TokenKind.Word ? scanner.Text.ToString().ToUpperInvariant() : "");
            words.Add(scanner.Kind switch
            {
                TokenKind.Word => scanner.Text.ToString().ToLowerInvariant(),
                TokenKind.QuotedName => scanner.Text.ToString(),
                TokenKind.Symbol when scanner.Text is "=" or "(" => scanner.Text.ToString(),
                _ => "",
            });
        }
        if (words.Count == 0) return new(RefusalReason.Empty);
        return RefuseToRead(words);
    }

    /// <param name="words">In lower case, with an empty text for each string, number or symbol. Quoted names keep their quotes.</param>
    protected abstract Refusal? RefuseToRead(IReadOnlyList<string> words);

    protected static bool HasSequence(IReadOnlyList<string> words, params ReadOnlySpan<string> sequence)
    {
        for (var i = 0; i + sequence.Length <= words.Count; i++)
        {
            var same = 0;
            while (same < sequence.Length && words[i + same] == sequence[same]) same++;
            if (same == sequence.Length) return true;
        }
        return false;
    }
}
