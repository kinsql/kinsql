using System.Text;
using System.Text.RegularExpressions;

namespace KinSQL.Provider.MySql;

public enum RefusalReason
{
    Empty,
    SeveralStatements,
    /// <summary>Its first word is not one that reads.</summary>
    NotARead,
    ControlCharacters,
    /// <summary>It has a comment that the server runs, like /*! … */.</summary>
    ExecutableComment,
    WritesFile,
    LocksRows,
}

/// <param name="Word">The word that is not allowed, in upper case, or empty.</param>
public readonly record struct Refusal(RefusalReason Reason, string Word = "");

/// <summary>
/// Decides whether a text may be sent over a read-only connection. The server
/// refuses changes to tables in a read-only transaction, but not everything
/// else: KILL, SET GLOBAL, GRANT, INTO OUTFILE or a COMMIT followed by another
/// statement get past it. So only one statement is accepted, and it has to
/// start with a word that reads.
/// </summary>
public static partial class ReadOnlyRule
{
    private static readonly HashSet<string> Reads = new(StringComparer.OrdinalIgnoreCase)
    {
        "select", "show", "describe", "desc", "explain", "with", "table", "values",
    };

    /// <returns>Why the text is refused, or null if it may run.</returns>
    public static Refusal? Refuse(string sql)
    {
        foreach (var c in sql)
        {
            // The server takes some of these as spaces, which could move where a comment starts.
            if (char.IsControl(c) && c is not ('\t' or '\n' or '\r')) return new(RefusalReason.ControlCharacters);
        }
        // Whether a backslash escapes a quote depends on a mode of the server.
        // Reading the text in both ways leaves nothing hidden inside quotes.
        return Refuse(sql, backslashEscapes: true) ?? Refuse(sql, backslashEscapes: false);
    }

    private static Refusal? Refuse(string sql, bool backslashEscapes)
    {
        if (Bare(sql, backslashEscapes) is not { } bare) return new(RefusalReason.ExecutableComment);
        bare = bare.Trim(' ', '\t', '\r', '\n', ';');
        if (bare.Length == 0) return new(RefusalReason.Empty);
        if (bare.Contains(';')) return new(RefusalReason.SeveralStatements);
        var word = FirstWord().Match(bare).Groups[1].Value;
        if (!Reads.Contains(word)) return new(RefusalReason.NotARead, word.ToUpperInvariant());
        if (WritesFile().IsMatch(bare)) return new(RefusalReason.WritesFile);
        if (Locks().IsMatch(bare)) return new(RefusalReason.LocksRows);
        return null;
    }

    /// <summary>
    /// The text without comments and with its quoted parts emptied, or null if
    /// it has a comment that the server runs.
    /// </summary>
    private static string? Bare(string sql, bool backslashEscapes)
    {
        var bare = new StringBuilder(sql.Length);
        for (var i = 0; i < sql.Length;)
        {
            var c = sql[i];
            var next = i + 1 < sql.Length ? sql[i + 1] : '\0';
            if (c == '#' || (c == '-' && next == '-' && (i + 2 == sql.Length || sql[i + 2] <= ' ')))
            {
                i = After("\n", i);
                bare.Append(' ');
            }
            else if (c == '/' && next == '*')
            {
                if (string.CompareOrdinal(sql, i + 2, "!", 0, 1) == 0 || string.CompareOrdinal(sql, i + 2, "M!", 0, 2) == 0) return null;
                i = After("*/", i + 2);
                bare.Append(' ');
            }
            else if (c is '\'' or '"' or '`')
            {
                for (i++; i < sql.Length; i++)
                {
                    if (sql[i] == '\\' && c != '`' && backslashEscapes) i++;
                    else if (sql[i] == c && i + 1 < sql.Length && sql[i + 1] == c) i++;
                    else if (sql[i] == c) break;
                }
                i++;
                bare.Append(c).Append(c);
            }
            else
            {
                bare.Append(c);
                i++;
            }
        }
        return bare.ToString();

        int After(string end, int from)
        {
            var at = sql.IndexOf(end, from, StringComparison.Ordinal);
            return at < 0 ? sql.Length : at + end.Length;
        }
    }

    [GeneratedRegex(@"^[\s(]*([a-z]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FirstWord();

    [GeneratedRegex(@"\b(outfile|dumpfile)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WritesFile();

    [GeneratedRegex(@"\bfor\s+(update|share)\b|\block\s+in\s+share\s+mode\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Locks();
}
