using System.Security.Cryptography;
using System.Text;

namespace KinSQL.Desktop.Ssh;

/// <summary>The key that an SSH server showed.</summary>
public sealed record HostKey(string Host, int Port, string Type, string Key)
{
    /// <summary>Like OpenSSH shows it.</summary>
    public string Fingerprint => "SHA256:" + Convert.ToBase64String(SHA256.HashData(Convert.FromBase64String(Key))).TrimEnd('=');

    public static HostKey From(string host, int port, byte[] key) => new(host, port, TypeOf(key), Convert.ToBase64String(key));

    // It starts with its type: four bytes with the length, and the text.
    private static string TypeOf(byte[] key)
    {
        var length = key.Length < 4 ? 0 : System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(key);
        return length > 0 && length <= key.Length - 4 ? Encoding.ASCII.GetString(key, 4, length) : "";
    }
}

/// <summary>Nobody has said yet that this server can be trusted.</summary>
public sealed class UnknownHostException(HostKey key) : Exception($"The server {key.Host} is not known. Its key is {key.Fingerprint}")
{
    public HostKey Key { get; } = key;
}

/// <summary>The server showed another key. Somebody could be in the middle.</summary>
public sealed class ChangedHostException(HostKey key) : Exception($"The key of the server {key.Host} has changed. The new one is {key.Fingerprint}")
{
    public HostKey Key { get; } = key;
}

/// <summary>The servers that are trusted: the ones the user accepted here, and the ones of OpenSSH.</summary>
public sealed class HostKeys(Func<IReadOnlyList<HostKey>> accepted, string? openSshFile = null)
{
    public static string OpenSshFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "known_hosts");

    public IReadOnlyList<HostKey> Of(string host, int port)
    {
        var keys = accepted().Where(key => key.Port == port && key.Host.Equals(host, StringComparison.OrdinalIgnoreCase)).ToList();
        if (openSshFile == null || !File.Exists(openSshFile)) return keys;
        try
        {
            keys.AddRange(ReadOpenSsh(File.ReadLines(openSshFile), host, port));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It only saves a question to the user.
        }
        return keys;
    }

    internal static IEnumerable<HostKey> ReadOpenSsh(IEnumerable<string> lines, string host, int port)
    {
        var name = (port == 22 ? host : $"[{host}]:{port}").ToLowerInvariant();
        foreach (var line in lines)
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            // A line with a mark is for authorities or for revoked keys.
            if (parts.Length < 3 || parts[0][0] is '#' or '@' || !IsFor(parts[0], name)) continue;
            if (Convert.TryFromBase64String(parts[2], new byte[parts[2].Length], out _)) yield return new(host, port, parts[1], parts[2]);
        }
    }

    private static bool IsFor(string names, string name)
    {
        // |1|salt|hash hides the names.
        if (names.StartsWith("|1|"))
        {
            var parts = names.Split('|');
            if (parts.Length != 4) return false;
            try
            {
                return CryptographicOperations.FixedTimeEquals(HMACSHA1.HashData(Convert.FromBase64String(parts[2]), Encoding.UTF8.GetBytes(name)), Convert.FromBase64String(parts[3]));
            }
            catch (FormatException)
            {
                return false;
            }
        }
        // Patterns are not used, so those servers are asked about.
        return names.Split(',').Contains(name, StringComparer.OrdinalIgnoreCase);
    }
}
