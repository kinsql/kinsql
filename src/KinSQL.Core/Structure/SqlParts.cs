using KinSQL.Core.Sql;

namespace KinSQL.Core.Structure;

/// <param name="Start">Where it is in the text.</param>
public readonly record struct SqlPiece(TokenKind Kind, string Text, int Start)
{
    public bool Is(string word) => Kind == TokenKind.Word && Text.Equals(word, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Takes apart the text of a CREATE TABLE, as the server gives it.</summary>
public static class SqlParts
{
    /// <summary>What is between the first parentheses, separated by its commas.</summary>
    public static List<string> Items(string sql, SqlSyntax syntax)
    {
        var items = new List<string>();
        var scanner = new SqlScanner(sql, syntax);
        var (depth, start) = (0, 0);
        while (scanner.Next())
        {
            if (scanner.Kind != TokenKind.Symbol) continue;
            if (scanner.Text is "(")
            {
                if (depth++ == 0) start = scanner.End;
            }
            else if (scanner.Text is ")" && --depth == 0 || (scanner.Text is "," && depth == 1))
            {
                items.Add(sql[start..scanner.Start].Trim());
                if (depth == 0) break;
                start = scanner.End;
            }
        }
        return items;
    }

    /// <summary>The words, names and symbols of a text, without spaces and comments. What is between parentheses is one piece.</summary>
    public static List<SqlPiece> Pieces(string sql, SqlSyntax syntax)
    {
        var pieces = new List<SqlPiece>();
        var scanner = new SqlScanner(sql, syntax);
        var (depth, start) = (0, 0);
        while (scanner.Next())
        {
            if (scanner.Kind == TokenKind.Symbol && scanner.Text is "(" && depth++ == 0) start = scanner.Start;
            else if (scanner.Kind == TokenKind.Symbol && scanner.Text is ")" && --depth == 0) pieces.Add(new(TokenKind.Symbol, sql[start..scanner.End], start));
            else if (depth == 0 && scanner.Kind is not (TokenKind.Space or TokenKind.Comment)) pieces.Add(new(scanner.Kind, scanner.Text.ToString(), scanner.Start));
        }
        return pieces;
    }

    /// <summary>The name without its quotes.</summary>
    public static string Name(string text)
    {
        if (text.Length < 2 || text[0] is not ('"' or '`' or '[')) return text;
        var quote = text[0] == '[' ? ']' : text[0];
        return text[1..^1].Replace($"{quote}{quote}", $"{quote}");
    }

    /// <summary>The names in a list like (a, b(10) DESC).</summary>
    public static List<string> Names(string list, SqlSyntax syntax) => Items(list, syntax).ConvertAll(item => Pieces(item, syntax) is [var first, ..] ? Name(first.Text) : item);

    /// <summary>Whether the text uses a name, as a word or between quotes.</summary>
    public static bool Mentions(string sql, string name, SqlSyntax syntax)
    {
        var scanner = new SqlScanner(sql, syntax);
        while (scanner.Next())
        {
            if (scanner.Kind == TokenKind.Word ? scanner.Text.Equals(name, StringComparison.OrdinalIgnoreCase)
                : scanner.Kind == TokenKind.QuotedName && Name(scanner.Text.ToString()).Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
