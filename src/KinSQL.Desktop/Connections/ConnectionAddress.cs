using KinSQL.Core.Connections;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Connections;

/// <summary>A connection written in one line, like postgresql://user:password@server:5432/database.</summary>
/// <param name="Profile">Without its password.</param>
public sealed record ConnectionAddress(Profile Profile, string Password)
{
    /// <summary>It is null if it is not one, or if it is of a database that KinSQL does not know.</summary>
    public static ConnectionAddress? Parse(string text)
    {
        text = text.Trim();
        if (text.StartsWith("jdbc:", StringComparison.OrdinalIgnoreCase)) text = text[5..];
        if (text.StartsWith("sqlite:", StringComparison.OrdinalIgnoreCase)) return FromFile(text[7..]);
        if (!Uri.TryCreate(text, UriKind.Absolute, out var address) || address.Host.Length == 0) return null;
        var provider = address.Scheme.ToLowerInvariant() switch
        {
            "postgresql" or "postgres" => "postgresql",
            "mysql" or "mariadb" => "mysql",
            _ => null,
        };
        if (provider == null || !Providers.Knows(provider)) return null;
        var options = address.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(pair => pair.Split('=', 2))
            .GroupBy(pair => pair[0].ToLowerInvariant()).ToDictionary(pair => pair.Key, pair => pair.First().Length > 1 ? Uri.UnescapeDataString(pair.First()[1]) : "");
        var user = address.UserInfo.Split(':', 2);
        var host = address.IdnHost;
        var profile = new Profile
        {
            Provider = provider,
            Host = host,
            Port = address.Port > 0 ? address.Port : Providers.Find(provider).DefaultPort,
            User = user[0].Length > 0 ? Uri.UnescapeDataString(user[0]) : options.GetValueOrDefault("user", ""),
            Database = Uri.UnescapeDataString(address.AbsolutePath.TrimStart('/')),
            Encryption = Read(options.GetValueOrDefault("sslmode") ?? options.GetValueOrDefault("ssl-mode") ?? ""),
        };
        profile = profile with { Name = profile.Database.Length > 0 ? profile.Database : host };
        return new(profile, user.Length > 1 ? Uri.UnescapeDataString(user[1]) : options.GetValueOrDefault("password", ""));
    }

    private static ConnectionAddress? FromFile(string path)
    {
        // sqlite:///C:/data/shop.db, sqlite:///home/me/shop.db and sqlite:shop.db
        if (path.StartsWith("//")) path = path[2..];
        if (path.Length > 2 && path[0] == '/' && path[2] == ':') path = path[1..];
        path = Uri.UnescapeDataString(path);
        return path.Length == 0 ? null : new(new Profile { Provider = "sqlite", Database = path, Name = Path.GetFileName(path) }, "");
    }

    // If it says nothing, the certificate is verified, as in any other new connection.
    private static Encryption Read(string mode) => mode.ToLowerInvariant() switch
    {
        "prefer" or "preferred" or "allow" or "disable" or "disabled" => Encryption.Preferred,
        "require" or "required" => Encryption.Required,
        _ => Encryption.Verified,
    };
}
