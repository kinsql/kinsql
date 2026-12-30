using System.Net;
using KinSQL.Core.Connections;

namespace KinSQL.ProviderTests;

/// <summary>
/// Where a test may write. The value comes from an environment variable, as
/// "host;port;user;password". Only servers of this computer are accepted, and
/// each test makes a database of its own, so real data is never touched.
/// </summary>
public sealed record TestServer(string Host, int Port, string User, string Password)
{
    public const string DatabasePrefix = "kinsql_test_";

    public static string NewDatabase() => DatabasePrefix + Guid.NewGuid().ToString("N")[..12];

    public ConnectionSettings Settings => new() { Host = Host, Port = Port, User = User, Password = Password, Encryption = Encryption.Preferred };

    /// <returns>Null if the variable is not set.</returns>
    public static TestServer? From(string variable)
    {
        if (Environment.GetEnvironmentVariable(variable) is not { Length: > 0 } value) return null;
        if (value.Split(';') is not [var host, var port, var user, var password]) throw new FormatException($"{variable} is not host;port;user;password");
        if (host != "localhost" && !(IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address)))
            throw new InvalidOperationException($"{variable} has to be a server of this computer, because the tests write to it");
        return new TestServer(host, int.Parse(port), user, password);
    }
}
