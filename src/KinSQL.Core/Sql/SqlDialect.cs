using KinSQL.Core.Transfer;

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
    /// <summary>It controls transactions in a way that KinSQL does not follow.</summary>
    TransactionControl,
    /// <summary>The server would save what is in the open transaction before running it.</summary>
    CommitsTransaction,
    /// <summary>It looks like a read, but the server cannot refuse what it changes, and nobody accepted that.</summary>
    NotGuarded,
    /// <summary>The connection only reads.</summary>
    ReadOnlyConnection,
    /// <summary>It has parameters, and also the marks that the database has for values.</summary>
    OtherMarks,
    NotSupported,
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

    // How to change rows

    /// <summary>What a query needs at its end to lock the rows that it reads. It is empty if the transaction locks everything.</summary>
    public virtual string LockRows => " FOR UPDATE";

    /// <summary>What follows the name of a table to insert a row with only default values.</summary>
    public virtual string DefaultRow => "DEFAULT VALUES";

    /// <summary>Compares the text of a column without looking at the case. In the pattern, a backslash goes before a % or a _ that is only a letter.</summary>
    public virtual string Like(string column, string pattern) => $"{column} LIKE {TextLiteral(pattern)}";

    public virtual bool ColumnsIgnoreCase => true;

    /// <summary>The name that the server understands.</summary>
    public virtual string Resolve(string name, bool isQuoted) => name;

    /// <summary>Whether a value of this type is written as bytes, like 0x00FF.</summary>
    public abstract bool IsBinary(string type, string value);

    /// <summary>Whether a number is written without quotes. The text has only digits, a point and a sign.</summary>
    protected abstract bool IsNumeric(string type, string text);
    protected abstract string BytesLiteral(ReadOnlySpan<char> hex);

    /// <summary>What a column of this type admits.</summary>
    /// <param name="isResult">It is the type of a result, which does not say its lengths.</param>
    public abstract ColumnType TypeOf(string type, bool isResult = false);

    /// <summary>Why a value of a parameter cannot be sent without changing it, or null.</summary>
    public virtual ValueProblem? Check(ParameterValue value) => value.Problem;

    protected virtual string TextLiteral(string text) => $"'{text.Replace("'", "''")}'";

    /// <summary>
    /// A value as it is written in SQL, so that what is shown to the user is what runs. The server converts texts to the
    /// type of the column, and refuses the ones that are not valid.
    /// </summary>
    /// <param name="text">As it is in the result. Bytes start with 0x.</param>
    /// <exception cref="FormatException">They are not bytes in hexadecimal.</exception>
    public string Literal(string text, bool isBinary, string type)
    {
        if (isBinary)
        {
            var hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text.AsSpan(2) : throw new FormatException("Bytes are written like 0x00FF");
            if (hex.Length % 2 != 0 || hex.ContainsAnyExcept(HexDigits)) throw new FormatException("Bytes are written like 0x00FF");
            return BytesLiteral(hex);
        }
        return IsPlainNumber(text) && IsNumeric(type, text) ? text : TextLiteral(text);
    }

    /// <summary>
    /// A value of a column, as it is written in SQL to compare it with the column that a foreign key joins to it. It finds the same rows
    /// as the key does in the server.
    /// </summary>
    /// <param name="text">As it is in the result. Bytes start with 0x.</param>
    /// <param name="from">The type of the column that has the value.</param>
    /// <param name="to">The type of the column that it is compared with.</param>
    /// <param name="isReferred">The value is the one that the key refers to, and it is compared with the column that has the key.</param>
    /// <returns>Null if the text is not enough to know the value, so other rows could be found.</returns>
    public abstract string? KeyLiteral(string text, bool isBinary, string from, string to, bool isReferred);

    private static readonly System.Buffers.SearchValues<char> HexDigits = System.Buffers.SearchValues.Create("0123456789abcdefABCDEF");

    /// <summary>Only digits, a point and a sign. A number with an exponent would lose digits, and as a text it does not.</summary>
    private static bool IsPlainNumber(string text)
    {
        var digits = text.AsSpan(text.StartsWith('-') ? 1 : 0);
        var point = digits.IndexOf('.');
        var whole = point < 0 ? digits : digits[..point];
        var rest = point < 0 ? default : digits[(point + 1)..];
        return whole.Length > 0 && !whole.ContainsAnyExceptInRange('0', '9') && !rest.ContainsAnyExceptInRange('0', '9') && (point < 0 || rest.Length > 0);
    }

    /// <summary>The name as it has to be written: with quotes only if it needs them.</summary>
    public string Write(string name) =>
        name.Length > 0 && (char.IsAsciiLetterLower(name[0]) || name[0] == '_') && !name.AsSpan().ContainsAnyExcept(PlainCharacters) && !IsKeyword(name) && !Reserved.Contains(name)
            ? name : Quote(name);

    /// <summary>Words that a name can only have between quotes, besides the ones that are colored. In lower case.</summary>
    protected virtual IReadOnlySet<string> Reserved => NothingReserved;
    private static readonly HashSet<string> NothingReserved = [];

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

    private static readonly HashSet<string> StateWords = new(
        ["set", "reset", "use", "pragma", "attach", "detach", "call", "do", "prepare", "execute", "deallocate", "listen", "unlisten", "declare", "begin", "handler", "discard"],
        StringComparer.Ordinal);

    private static readonly HashSet<string> TransactionSettings =
    [
        "transaction", "autocommit", "completion_type", "tx_read_only", "tx_isolation", "transaction_read_only", "transaction_isolation",
        "default_transaction_read_only", "default_transaction_isolation", "default_transaction_deferrable",
    ];

    /// <summary>
    /// Whether the server refuses the changes of what looks like a read also inside a transaction that can write. If it does
    /// not, no text is enough to know that it only reads: a view can call a function that writes.
    /// </summary>
    public virtual bool GuardsReadsInTransactions => true;

    /// <summary>Whether its files can have orders for its own program, like \connect of psql.</summary>
    public virtual bool HasClientCommands => false;

    /// <summary>Whether it loads rows that follow it in the file, and that are not SQL.</summary>
    public virtual bool IsCopyFromFile(string sql) => false;

    /// <summary>The settings that change whether a backslash is a normal character. KinSQL needs to know where each text ends.</summary>
    internal bool ChangesHowTextsAreRead(string sql)
    {
        var text = WithoutComment(sql).TrimStart();
        return text.StartsWith("SET", StringComparison.OrdinalIgnoreCase)
            && (text.Contains("NO_BACKSLASH_ESCAPES", StringComparison.OrdinalIgnoreCase)
                || (text.Contains("standard_conforming_strings", StringComparison.OrdinalIgnoreCase) && text.Contains("off", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>What a statement like /*!40101 SET … */ runs, or the same text if it has anything else.</summary>
    internal string WithoutComment(string sql)
    {
        var scanner = new SqlScanner(sql, Syntax);
        string? inside = null;
        while (scanner.Next())
        {
            if (scanner.Kind is TokenKind.Space or TokenKind.Comment) continue;
            if (inside != null || scanner.Kind != TokenKind.ExecutableComment || !scanner.Text.StartsWith("/*!") || !scanner.Text.EndsWith("*/")) return sql;
            inside = scanner.Text[3..^2].TrimStart("0123456789").ToString();
        }
        return inside ?? sql;
    }

    /// <summary>What is refused in the editor, and a script can go without.</summary>
    internal bool IsSkippedInScripts(Refusal refusal) => refusal is { Reason: RefusalReason.TransactionControl, Word: "SET" } or { Reason: RefusalReason.NotSupported, Word: "LOCK" or "UNLOCK" };

    /// <summary>Whether the server ends the open transaction to run it.</summary>
    protected virtual bool Commits(IReadOnlyList<string> words) => false;

    /// <summary>Words that start something that this database does not let KinSQL follow.</summary>
    protected virtual bool IsNotFollowed(IReadOnlyList<string> words) => false;

    /// <summary>
    /// Says what one statement does. In case of doubt it writes, so the user is asked and the
    /// connection has to allow it.
    /// </summary>
    public StatementInfo Classify(string sql)
    {
        var refusal = RefuseToRead(sql);
        if (refusal?.Reason == RefusalReason.Empty) return new(StatementKind.Read) { Refusal = refusal };
        if (SqlScript.Split(sql, Syntax).Count != 1) return new(StatementKind.Write) { Refusal = new(RefusalReason.SeveralStatements) };

        var scanner = new SqlScanner(sql, Syntax);
        var words = new List<string>();
        bool runsComment = false, hasWhere = false, changesRows = false;
        var depth = 0;
        while (scanner.Next())
        {
            switch (scanner.Kind)
            {
                case TokenKind.Space or TokenKind.Comment or TokenKind.Semicolon: continue;
                case TokenKind.ExecutableComment: runsComment = true; continue;
                case TokenKind.Symbol when scanner.Text is "(": depth++; break;
                case TokenKind.Symbol when scanner.Text is ")": depth--; break;
                case TokenKind.Word when depth == 0:
                    hasWhere |= scanner.Text.Equals("where", StringComparison.OrdinalIgnoreCase);
                    break;
            }
            if (scanner.Kind == TokenKind.Symbol && words.Count == 0) continue;
            var word = scanner.Kind == TokenKind.Word ? scanner.Text.ToString().ToLowerInvariant() : "";
            // Also "WITH … DELETE", and not "ON UPDATE" or "FOR UPDATE".
            changesRows |= word is "delete" or "update" && (words.Count == 0 || (depth == 0 && words[0] == "with"));
            words.Add(word);
        }
        if (words.Count == 0) return new(StatementKind.Write) { IsBroad = true, LeavesState = true, Commits = true };

        var first = words[0];
        var isPlain = !runsComment && words.Skip(1).All(word => word is "work" or "transaction");
        if (refusal != null) switch (first)
            {
                case "begin" when isPlain:
                case "start" when isPlain && words.Count == 2: return new(StatementKind.Begin);
                case "commit" or "end" when isPlain: return new(StatementKind.Commit);
                case "rollback" or "abort" when isPlain: return new(StatementKind.Rollback);
                case "commit" or "end" or "rollback" or "abort" or "savepoint" or "release" or "xa":
                case "begin" when words.Count == 1 || words[1] != "not":
                case "start" or "prepare" when words.Count > 1 && words[1] == "transaction":
                case "set" when words.Any(TransactionSettings.Contains):
                    return new(StatementKind.Write) { Refusal = new(RefusalReason.TransactionControl, first.ToUpperInvariant()) };
            }
        if (IsNotFollowed(words)) return new(StatementKind.Write) { Refusal = new(RefusalReason.NotSupported, first.ToUpperInvariant()) };
        // Something like WITH … DELETE looks like a read, and it is the server that refuses it.
        return new(refusal == null ? StatementKind.Read : StatementKind.Write)
        {
            IsBroad = runsComment || first is "drop" or "truncate" || (first == "alter" && words.Any(word => word is "drop" or "truncate" or "discard"))
                || (first == "create" && HasSequence(words, "or", "replace", "table")) || (changesRows && !hasWhere),
            LeavesState = runsComment || refusal?.Reason == RefusalReason.HasEffects || StateWords.Contains(first) || words.Contains("temporary") || words.Contains("temp"),
            Commits = runsComment || Commits(words),
        };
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
