using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Ssh;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Connections;

/// <param name="Skipped">How many are of databases that KinSQL does not know.</param>
internal sealed record ImportedConnections(IReadOnlyList<Profile> Profiles, int Skipped);

/// <summary>
/// Reads the connections that other programs saved: data-sources.json of DBeaver, the servers that pgAdmin exports,
/// connections.xml of MySQL Workbench and pg_service.conf. Passwords are not read, also if the file has them.
/// </summary>
internal static class ConnectionFiles
{
    private const long MaxSize = 20 * 1024 * 1024;

    /// <exception cref="FormatException">It is not a file of connections.</exception>
    public static ImportedConnections Read(string path)
    {
        if (new FileInfo(path).Length > MaxSize) throw new FormatException("It is too large to be a file of connections");
        return Parse(File.ReadAllText(path));
    }

    internal static ImportedConnections Parse(string text)
    {
        var start = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        try
        {
            return start.StartsWith('{') ? FromJson(start) : start.StartsWith('<') ? FromWorkbench(start) : FromServices(start);
        }
        catch (Exception error) when (error is JsonException or XmlException or InvalidOperationException)
        {
            throw new FormatException("It is not a file of connections", error);
        }
    }

    private static ImportedConnections FromJson(string text)
    {
        using var json = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (json.RootElement.TryGetProperty("connections", out var connections)) return FromDBeaver(connections);
        if (json.RootElement.TryGetProperty("Servers", out var servers)) return FromPgAdmin(servers);
        throw new FormatException("It is not a file of connections");
    }

    private static ImportedConnections FromDBeaver(JsonElement connections)
    {
        var found = new List<Profile>();
        var skipped = 0;
        foreach (var item in connections.EnumerateObject())
        {
            var provider = Text(item.Value, "provider") switch { "postgresql" => "postgresql", "mysql" or "mariadb" => "mysql", "sqlite" => "sqlite", _ => "" };
            if (provider.Length == 0 || !Providers.Knows(provider) || !item.Value.TryGetProperty("configuration", out var settings))
            {
                skipped++;
                continue;
            }
            found.Add(Make(Text(item.Value, "name"), provider, Text(settings, "host"), Text(settings, "port"), Text(settings, "user"), Text(settings, "database"),
                Text(settings, "type") switch { "dev" => DatabaseEnvironment.Development, "test" => DatabaseEnvironment.Staging, _ => DatabaseEnvironment.Production }) is var profile && Tunnel(settings) is { } hop
                ? profile with { Options = new() { Hops = [hop] } } : profile);
        }
        return new(found, skipped);

        static SshHop? Tunnel(JsonElement settings)
        {
            if (!settings.TryGetProperty("handlers", out var handlers) || !handlers.TryGetProperty("ssh_tunnel", out var tunnel)) return null;
            if (!(tunnel.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.True) || !tunnel.TryGetProperty("properties", out var values)) return null;
            var login = Text(values, "authType") switch { "PUBLIC_KEY" => SshLogin.Key, "AGENT" => SshLogin.Agent, _ => SshLogin.Password };
            return new() { Host = Text(values, "host"), Port = Port(Text(values, "port"), 22), User = Text(tunnel, "user"), Login = login, KeyFile = login == SshLogin.Key ? Text(values, "keyPath") : "" };
        }
    }

    private static ImportedConnections FromPgAdmin(JsonElement servers) => new([.. servers.EnumerateObject().Select(server => Make(Text(server.Value, "Name"), "postgresql", Text(server.Value, "Host"), Text(server.Value, "Port"),
        Text(server.Value, "Username"), Text(server.Value, "MaintenanceDB"), DatabaseEnvironment.Production))], 0);

    private static ImportedConnections FromWorkbench(string text)
    {
        // Without a definition of its own, so it cannot read other files.
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var found = new List<Profile>();
        foreach (var item in XDocument.Load(reader).Descendants("value").Where(value => (string?)value.Attribute("struct-name") == "db.mgmt.Connection"))
        {
            var values = item.Elements("value").FirstOrDefault(value => (string?)value.Attribute("key") == "parameterValues");
            if (values == null) continue;
            var profile = Make(Value(item, "name"), "mysql", Value(values, "hostName"), Value(values, "port"), Value(values, "userName"), Value(values, "schema"), DatabaseEnvironment.Production);
            if (Value(values, "sshHost") is { Length: > 0 } ssh)
            {
                var (host, port) = ssh.LastIndexOf(':') is > 0 and var at ? (ssh[..at], Port(ssh[(at + 1)..], 22)) : (ssh, 22);
                var key = Value(values, "sshKeyFile");
                profile = profile with { Options = new() { Hops = [new() { Host = host, Port = port, User = Value(values, "sshUserName"), Login = key.Length > 0 ? SshLogin.Key : SshLogin.Password, KeyFile = key }] } };
            }
            found.Add(profile);
        }
        return found.Count > 0 ? new(found, 0) : throw new FormatException("It has no connections");

        static string Value(XElement from, string key) => (string?)from.Elements().FirstOrDefault(element => (string?)element.Attribute("key") == key) ?? "";
    }

    private static ImportedConnections FromServices(string text)
    {
        var sections = new List<(string Name, Dictionary<string, string> Values)>();
        foreach (var line in text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0 && line[0] != '#'))
        {
            if (line[0] == '[' && line[^1] == ']') sections.Add((line[1..^1], new(StringComparer.OrdinalIgnoreCase)));
            else if (sections.Count > 0 && line.IndexOf('=') is > 0 and var at) sections[^1].Values[line[..at].Trim()] = line[(at + 1)..].Trim();
            else throw new FormatException("It is not a file of connections");
        }
        if (sections.Count == 0) throw new FormatException("It has no connections");
        return new([.. sections.Select(section => ToProfile(section.Name, section.Values))], 0);

        static Profile ToProfile(string name, Dictionary<string, string> values)
        {
            string Get(string key) => values.GetValueOrDefault(key, "");
            return Make(name, "postgresql", Get("host"), Get("port"), Get("user"), Get("dbname"), DatabaseEnvironment.Production) with
            {
                Encryption = Get("sslmode") switch { "prefer" or "allow" or "disable" => Encryption.Preferred, "require" => Encryption.Required, "verify-ca" => Encryption.Authority, _ => Encryption.Verified },
                Options = new() { AuthorityFile = Get("sslrootcert"), CertificateFile = Get("sslcert"), KeyFile = Get("sslkey") },
            };
        }
    }

    private static Profile Make(string name, string provider, string host, string port, string user, string database, DatabaseEnvironment environment)
    {
        var isFile = Providers.Find(provider).IsFile;
        if (!isFile && host.Length == 0) host = "localhost";
        return new()
        {
            Name = name.Length > 0 ? name : isFile ? Path.GetFileName(database) : host,
            Provider = provider,
            Host = isFile ? "" : host,
            Port = isFile ? 0 : Port(port, Providers.Find(provider).DefaultPort),
            User = isFile ? "" : user,
            Database = database,
            Encryption = Encryption.Verified,
            Environment = environment,
        };
    }

    private static int Port(string text, int otherwise) => int.TryParse(text, out var port) && port is > 0 and <= 65535 ? port : otherwise;

    private static string Text(JsonElement from, string name) => !from.TryGetProperty(name, out var value) ? "" : value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number => value.GetRawText(),
        _ => "",
    };
}
