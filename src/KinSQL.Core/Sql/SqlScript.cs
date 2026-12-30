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
        var scanner = new SqlScanner(sql, syntax);
        var delimiter = ";";
        var words = 0;
        int start = -1, end = -1, depth = 0;
        bool creates = false, isRoutine = false, afterEnd = false;

        while (scanner.Next())
        {
            var kind = scanner.Kind;
            if (kind is TokenKind.Space) continue;
            if (kind is TokenKind.Comment && start < 0) continue;

            if (delimiter == ";" ? kind == TokenKind.Semicolon && depth == 0 : kind is TokenKind.Word or TokenKind.Symbol or TokenKind.Semicolon)
            {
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
                    scanner.End = scanner.Start + at + delimiter.Length;
                    Finish();
                    continue;
                }
            }

            if (kind == TokenKind.Word && start < 0 && syntax.Delimiter && scanner.Text.Equals("delimiter", StringComparison.OrdinalIgnoreCase))
            {
                var line = sql[scanner.End..];
                var length = line.IndexOf('\n');
                if (length >= 0) line = line[..length];
                scanner.End += line.Length;
                if (line.Trim() is { Length: > 0 } text) delimiter = text.ToString();
                continue;
            }

            if (start < 0) start = scanner.Start;
            if (kind != TokenKind.Comment) end = scanner.End;
            if (kind == TokenKind.Word) Follow(scanner.Text);
            else if (kind != TokenKind.Comment) afterEnd = false;
        }
        Finish();
        return statements;

        void Finish()
        {
            if (start >= 0 && end > start) statements.Add(new Statement(start, end - start));
            start = end = -1;
            depth = words = 0;
            creates = isRoutine = afterEnd = false;
        }

        // Only looks for the end of a routine. In any other statement BEGIN and CASE do not matter.
        void Follow(ReadOnlySpan<char> word)
        {
            words++;
            if (words == 1) creates = Is(word, "create") || Is(word, "alter");
            // BEGIN NOT ATOMIC, of MariaDB
            if (words == 1 && Is(word, "begin")) { depth = 0; return; }
            if (words == 2 && !creates && Is(word, "not")) { isRoutine = true; depth = 1; return; }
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
