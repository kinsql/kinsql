using System.Text;

namespace KinSQL.Core.Sql;

/// <summary>Takes the passwords out of a text before it is written to the disk.</summary>
public static class SqlSecrets
{
    private const string Hidden = "'***'";
    // IDENTIFIED WITH plugin BY 'x', PASSWORD = 'x', ENCRYPTED PASSWORD 'x', PASSWORD('x')
    private const int Reach = 6;

    /// <summary>
    /// The same text, without the strings that follow a word like PASSWORD or IDENTIFIED. A
    /// password in another place, like the values of an INSERT, cannot be recognized.
    /// </summary>
    public static string Hide(string sql, SqlSyntax syntax)
    {
        StringBuilder? result = null;
        var copied = 0;
        var near = 0;
        var scanner = new SqlScanner(sql, syntax);
        while (scanner.Next())
        {
            if (scanner.Kind is TokenKind.Space) continue;
            // A comment that the server runs, or that was a statement before.
            var isText = scanner.Kind is TokenKind.String or TokenKind.QuotedName or TokenKind.Comment or TokenKind.ExecutableComment;
            if ((scanner.Kind is TokenKind.String or TokenKind.QuotedName && near > 0) || (isText && HasPassword(scanner.Text)))
            {
                result ??= new StringBuilder(sql.Length);
                result.Append(sql, copied, scanner.Start - copied)
                    .Append(scanner.Kind is TokenKind.Comment or TokenKind.ExecutableComment ? "/* *** */\n" : Hidden);
                copied = scanner.End;
                near = 0;
                continue;
            }
            near = scanner.Kind == TokenKind.Semicolon ? 0
                : scanner.Kind is TokenKind.Word or TokenKind.QuotedName && IsSecretWord(scanner.Text) ? Reach
                : Math.Max(0, near - 1);
        }
        return result == null ? sql : result.Append(sql, copied, sql.Length - copied).ToString();
    }

    /// <summary>
    /// The same text, without any string if there is a name like PASSWORD. For statements that KinSQL writes, where the
    /// value can be far from its name.
    /// </summary>
    public static string HideValues(string sql, SqlSyntax syntax)
    {
        var scanner = new SqlScanner(sql, syntax);
        var isSecret = false;
        while (scanner.Next()) isSecret |= scanner.Kind is TokenKind.Word or TokenKind.QuotedName && IsSecretWord(scanner.Text);
        if (!isSecret) return Hide(sql, syntax);
        var result = new StringBuilder(sql.Length);
        scanner = new SqlScanner(sql, syntax);
        while (scanner.Next()) result.Append(scanner.Kind is TokenKind.String or TokenKind.Number ? Hidden : scanner.Text);
        return result.ToString();
    }

    /// <summary>Whether what is called like this is usually a password or something like it.</summary>
    public static bool IsSecretName(string name) => IsSecretWord(name) || Has(name, "token") || name.Equals("pwd", StringComparison.OrdinalIgnoreCase) || name.Equals("pin", StringComparison.OrdinalIgnoreCase);

    private static bool IsSecretWord(ReadOnlySpan<char> word) =>
        Has(word, "password") || Has(word, "passwd") || Has(word, "passphrase") || Has(word, "secret") || word.Equals("identified", StringComparison.OrdinalIgnoreCase);

    // Connection texts, like 'host=a password=b', and postgres://user:password@host
    private static bool HasPassword(ReadOnlySpan<char> text)
    {
        foreach (var name in (ReadOnlySpan<string>)["password", "passwd", "pwd", "identified"])
        {
            var at = text.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            var rest = text[(at + name.Length)..].TrimStart();
            if (rest.Length > 0 && (rest[0] is '=' or '\'' or '"' || rest.StartsWith("by", StringComparison.OrdinalIgnoreCase))) return true;
        }
        var user = text.IndexOf("://");
        if (user < 0) return false;
        var host = text[(user + 3)..].IndexOf('@');
        return host > 0 && text.Slice(user + 3, host).Contains(':');
    }

    private static bool Has(ReadOnlySpan<char> word, string part) => word.Contains(part, StringComparison.OrdinalIgnoreCase);
}
