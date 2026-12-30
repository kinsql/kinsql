namespace KinSQL.Core.Connections;

public enum ErrorKind { Other, MissingColumn, MissingTable, Syntax, Denied, Duplicate, WrongLogin, MissingDatabase }

/// <summary>An error as the server said it.</summary>
/// <param name="Message">With its own words.</param>
/// <param name="Name">The table, the column or the text that it is about, or empty.</param>
public sealed record ServerError(string Message, ErrorKind Kind, string Name = "")
{
    /// <summary>The number that the server gives to this kind of error.</summary>
    public string Code { get; init; } = "";
    /// <summary>What the server proposes, or empty.</summary>
    public string Hint { get; init; } = "";
    /// <summary>Which character of the statement it is about, from 1. Zero if the server does not say it.</summary>
    public int Position { get; init; }
    /// <summary>Which line of the statement it is about, from 1. Zero if the server does not say it.</summary>
    public int Line { get; init; }
    /// <summary>The text of the statement from where it is wrong, if the server says it like this.</summary>
    public string Near { get; init; } = "";

    /// <summary>What is between quotes in a message.</summary>
    public static string Quoted(string message, char open, char close)
    {
        var start = message.IndexOf(open);
        var end = start < 0 ? -1 : message.IndexOf(close, start + 1);
        return end < 0 ? "" : message[(start + 1)..end];
    }

    /// <summary>
    /// Where the problem is in the statement. If the server does not say it, it is where the name is written, if it is
    /// only written once.
    /// </summary>
    /// <returns>The start and the length, or null.</returns>
    public (int Start, int Length)? Find(string sql, Sql.SqlSyntax syntax)
    {
        var name = Name[(Name.LastIndexOf('.') + 1)..];
        if (Position > 0 && Position <= sql.Length)
        {
            var scanner = new Sql.SqlScanner(sql, syntax);
            while (scanner.Next())
            {
                if (scanner.End < Position) continue;
                // With a qualified name, it says where the first part is.
                var start = scanner.Start;
                var length = scanner.End - start;
                while (name.Length > 0 && scanner.Text.Trim("\"`[]") is var text && !text.Equals(name, StringComparison.OrdinalIgnoreCase) && scanner.Next() && scanner.Start < Position + 200)
                {
                    if (!scanner.Text.Trim("\"`[]").Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                    return (scanner.Start, scanner.End - scanner.Start);
                }
                return (start, length);
            }
        }
        if (Near.Length > 0 && sql.IndexOf(Near, StringComparison.Ordinal) is >= 0 and var near && sql.IndexOf(Near, near + 1, StringComparison.Ordinal) < 0)
        {
            var scanner = new Sql.SqlScanner(sql, syntax);
            while (scanner.Next()) if (scanner.End > near) return (scanner.Start, scanner.End - scanner.Start);
        }
        if (name.Length == 0) return null;
        (int, int)? found = null;
        var line = 1;
        var all = new Sql.SqlScanner(sql, syntax);
        while (all.Next())
        {
            var isIt = (all.Kind is Sql.TokenKind.Word or Sql.TokenKind.QuotedName || (Kind == ErrorKind.Syntax && all.Kind == Sql.TokenKind.Symbol)) && all.Text.Trim("\"`[]").Equals(name, StringComparison.OrdinalIgnoreCase);
            if (isIt && (Line == 0 || line == Line))
            {
                if (found != null) return Kind is ErrorKind.MissingColumn or ErrorKind.MissingTable ? found : null;
                found = (all.Start, all.End - all.Start);
            }
            line += all.Text.Count('\n');
        }
        return found;
    }

    /// <summary>The name that looks the most like another one, if it is close enough to be a mistake.</summary>
    public static string? Closest(string name, IEnumerable<string> names)
    {
        // Any short name looks like another one.
        if (name.Length < 3) return null;
        var most = Math.Max(1, name.Length / 3);
        string? best = null;
        foreach (var other in names)
        {
            if (Math.Abs(other.Length - name.Length) > most) continue;
            var distance = Distance(name.ToLowerInvariant(), other.ToLowerInvariant());
            if (distance > most || distance == 0) continue;
            (best, most) = (other, distance - 1);
            if (most == 0) break;
        }
        return best;
    }

    private static int Distance(string a, string b)
    {
        var before = new int[b.Length + 1];
        var row = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) before[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
                row[j] = Math.Min(Math.Min(row[j - 1], before[j]) + 1, before[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (before, row) = (row, before);
        }
        return before[b.Length];
    }
}
