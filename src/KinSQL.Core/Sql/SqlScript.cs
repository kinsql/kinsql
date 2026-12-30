namespace KinSQL.Core.Sql;

/// <summary>Where a statement is in a text, without the separator.</summary>
public readonly record struct Statement(int Start, int Length)
{
    public int End => Start + Length;
    public string In(string sql) => sql.Substring(Start, Length);
}

public static class SqlScript
{
    /// <summary>
    /// Separates the statements of a text. A routine with BEGIN … END is one, even if it has
    /// separators inside.
    /// </summary>
    public static List<Statement> Split(ReadOnlySpan<char> sql, SqlSyntax syntax)
    {
        var statements = new List<Statement>();
        var delimiter = ";";
        var position = 0;
        while (TryNext(sql, syntax, ref delimiter, ref position, true, out var statement)) statements.Add(statement);
        return statements;
    }

    /// <summary>Finds the next statement of a text that can be only the start of a longer one.</summary>
    /// <param name="delimiter">What separates the statements. The text can change it.</param>
    /// <param name="position">Where to start. If a statement is found, it is moved after it.</param>
    /// <param name="isWhole">If not, a statement is only found when the text says that it has ended.</param>
    public static bool TryNext(ReadOnlySpan<char> sql, SqlSyntax syntax, ref string delimiter, ref int position, bool isWhole, out Statement statement)
    {
        var scanner = new SqlScanner(sql, syntax) { End = position };
        var words = 0;
        int start = -1, end = -1, depth = 0;
        bool creates = false, isRoutine = false, afterEnd = false;
        statement = default;

        while (scanner.Next())
        {
            // With more text, the last piece could be longer.
            if (!isWhole && scanner.End == sql.Length) return false;
            var kind = scanner.Kind;
            if (kind is TokenKind.Space || (kind is TokenKind.Comment && start < 0))
            {
                if (start < 0) position = scanner.End;
                continue;
            }

            if (delimiter == ";" ? kind == TokenKind.Semicolon && depth == 0 : kind is TokenKind.Word or TokenKind.Symbol or TokenKind.Semicolon)
            {
                if (!isWhole && scanner.Start + delimiter.Length > sql.Length) return false;
                var at = delimiter == ";" ? 0
                    : kind == TokenKind.Word ? scanner.Text.IndexOf(delimiter)
                    : sql[scanner.Start..].StartsWith(delimiter) ? 0 : -1;
                if (at >= 0)
                {
                    if (at > 0)
                    {
                        if (start < 0) start = scanner.Start;
                        end = scanner.Start + at;
                    }
                    scanner.End = position = scanner.Start + at + delimiter.Length;
                    if (start < 0) continue;
                    statement = new Statement(start, end - start);
                    return true;
                }
            }

            if (kind == TokenKind.Word && start < 0 && syntax.Delimiter && scanner.Text.Equals("delimiter", StringComparison.OrdinalIgnoreCase))
            {
                var line = sql[scanner.End..];
                var length = line.IndexOf('\n');
                if (length < 0 && !isWhole) return false;
                if (length >= 0) line = line[..length];
                scanner.End = position = scanner.End + line.Length;
                if (line.Trim() is { Length: > 0 } text) delimiter = text.ToString();
                continue;
            }

            if (start < 0) start = scanner.Start;
            if (kind != TokenKind.Comment) end = scanner.End;
            if (kind == TokenKind.Word) Follow(scanner.Text);
            else if (kind != TokenKind.Comment) afterEnd = false;
        }
        if (!isWhole || start < 0) return false;
        position = sql.Length;
        statement = new Statement(start, end - start);
        return true;

        // Only looks for the end of a routine. In any other statement BEGIN and CASE do not matter.
        void Follow(ReadOnlySpan<char> word)
        {
            words++;
            if (words == 1) creates = Is(word, "create") || Is(word, "alter");
            // BEGIN NOT ATOMIC, of MariaDB
            if (words == 1 && Is(word, "begin")) { depth = 0; return; }
            if (words == 2 && !creates && Is(word, "not")) { isRoutine = true; depth = 1; return; }
            // The columns of a table can have any name.
            if (creates && !isRoutine && (Is(word, "table") || Is(word, "view") || Is(word, "index") || Is(word, "database") || Is(word, "schema") || Is(word, "type"))) creates = false;
            if (creates && words <= 12 && (Is(word, "trigger") || Is(word, "procedure") || Is(word, "function") || Is(word, "event"))) isRoutine = true;
            if (!isRoutine) return;
            if (afterEnd)
            {
                afterEnd = false;
                if (Is(word, "if") || Is(word, "loop") || Is(word, "while") || Is(word, "repeat")) { depth++; return; }
                if (Is(word, "case")) return;
            }
            if (Is(word, "begin") || Is(word, "case")) depth++;
            else if (Is(word, "end") && depth > 0)
            {
                depth--;
                afterEnd = true;
            }
        }
    }

    /// <summary>The statement where the caret is, or the last one before it.</summary>
    public static Statement? At(IReadOnlyList<Statement> statements, int caret)
    {
        Statement? found = null;
        foreach (var statement in statements)
        {
            if (statement.Start > caret) return found ?? statement;
            found = statement;
        }
        return found;
    }

    private static bool Is(ReadOnlySpan<char> word, string other) => word.Equals(other, StringComparison.OrdinalIgnoreCase);
}
