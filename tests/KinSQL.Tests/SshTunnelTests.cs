using System.Net;
using System.Net.Sockets;
using System.Text;
using KinSQL.Desktop.Ssh;
using KinSQL.ProviderTests;
using Renci.SshNet.Common;
using Xunit;

namespace KinSQL.Tests;

/// <summary>
/// With a real OpenSSH server. KINSQL_TEST_SSH is host;port;user;folder;password. The folder has the keys "user", "locked", which has the
/// passphrase kinsql-test, and "other", which the server does not accept. The password can be empty.
/// </summary>
public sealed class SshTunnelTests : IDisposable
{
    private static readonly string[] Server = (Environment.GetEnvironmentVariable("KINSQL_TEST_SSH") ?? "").Split(';');

    private readonly TcpListener _echo = new(IPAddress.Loopback, 0);
    private readonly List<HostKey> _accepted = [];

    public SshTunnelTests()
    {
        _echo.Start();
        _ = AnswerAsync();
    }

    public void Dispose() => _echo.Dispose();

    /// <summary>Says hello to whoever arrives, and gives back what it receives.</summary>
    private async Task AnswerAsync()
    {
        try
        {
            while (true)
            {
                var client = await _echo.AcceptTcpClientAsync();
                _ = client.GetStream().CopyToAsync(client.GetStream());
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // The test ended.
        }
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static SshHop Hop(string key = "user")
    {
        if (Server.Length < 5) Assert.Skip("There is no KINSQL_TEST_SSH");
        return new() { Host = Server[0], Port = int.Parse(Server[1]), User = Server[2], KeyFile = Path.Combine(Server[3], key) };
    }

    private SshTunnel Tunnel(string secret = "", params SshHop[] hops) =>
        new(hops, [.. hops.Select(_ => secret)], new HostKeys(() => _accepted), "127.0.0.1", ((IPEndPoint)_echo.LocalEndpoint).Port);

    private async Task Accept(SshHop hop)
    {
        await using var tunnel = Tunnel("", hop);
        _accepted.Add((await Assert.ThrowsAsync<UnknownHostException>(() => tunnel.EnsureAsync(Cancel))).Key);
    }

    private static async Task Works(SshTunnel tunnel)
    {
        await tunnel.EnsureAsync(Cancel);
        using var client = new TcpClient();
        await client.ConnectAsync(tunnel.LocalHost, tunnel.LocalPort, Cancel);
        await client.GetStream().WriteAsync("hello"u8.ToArray(), Cancel);
        var answer = new byte[5];
        await client.GetStream().ReadExactlyAsync(answer, Cancel).AsTask().WaitAsync(TimeSpan.FromSeconds(10), Cancel);
        Assert.Equal("hello", Encoding.ASCII.GetString(answer));
    }

    [Fact]
    public async Task OnlyConnectsToServersThatWereAccepted()
    {
        var hop = Hop();
        await Accept(hop);
        await using (var tunnel = Tunnel("", hop)) await Works(tunnel);
        // The key of somebody in the middle.
        var mine = _accepted[0];
        _accepted[0] = mine with { Key = Convert.ToBase64String([.. Convert.FromBase64String(mine.Key)[..^1], 1]) };
        await using (var tunnel = Tunnel("", hop)) await Assert.ThrowsAsync<ChangedHostException>(() => tunnel.EnsureAsync(Cancel));
        // Another type of key does not make it look like a new server.
        _accepted[0] = mine with { Type = "ssh-dss" };
        await using (var tunnel = Tunnel("", hop)) Assert.IsNotType<UnknownHostException>(await Record.ExceptionAsync(() => tunnel.EnsureAsync(Cancel)));
    }

    [Fact]
    public async Task GoesThroughAnotherServer()
    {
        var hop = Hop();
        await Accept(hop);
        await using var tunnel = Tunnel("", hop, hop);
        await Works(tunnel);
    }

    [Fact]
    public async Task UsesAKeyWithPassphrase()
    {
        var hop = Hop("locked");
        await Accept(Hop());
        Assert.True(SshTunnel.NeedsPassphrase(hop.KeyFile));
        Assert.False(SshTunnel.NeedsPassphrase(Hop().KeyFile));
        await using (var tunnel = Tunnel("kinsql-test", hop)) await Works(tunnel);
        await using (var tunnel = Tunnel("wrong", hop)) await Assert.ThrowsAnyAsync<Exception>(() => tunnel.EnsureAsync(Cancel));
        await using (var tunnel = Tunnel("", Hop("other"))) await Assert.ThrowsAsync<SshAuthenticationException>(() => tunnel.EnsureAsync(Cancel));
    }

    [Fact]
    public async Task UsesAPassword()
    {
        var hop = Hop() with { Login = SshLogin.Password };
        if (Server[4].Length == 0) Assert.Skip("There is no password in KINSQL_TEST_SSH");
        await Accept(hop);
        await using (var tunnel = Tunnel(Server[4], hop)) await Works(tunnel);
        await using (var tunnel = Tunnel("wrong", hop)) await Assert.ThrowsAsync<SshAuthenticationException>(() => tunnel.EnsureAsync(Cancel));
    }

    [Fact]
    public async Task UsesTheAgent()
    {
        if (Environment.GetEnvironmentVariable("KINSQL_TEST_SSH_AGENT") != "1") Assert.Skip("There is no KINSQL_TEST_SSH_AGENT");
        var hop = Hop() with { Login = SshLogin.Agent };
        await Accept(Hop());
        await using var tunnel = Tunnel("", hop);
        await Works(tunnel);
    }

    [Fact]
    public async Task ConnectsAgainWithTheSamePort()
    {
        var hop = Hop();
        using var proxy = new FailingProxy(new TestServer(hop.Host, hop.Port, "", ""));
        hop = hop with { Host = proxy.Address.Host, Port = proxy.Address.Port };
        await Accept(hop);
        await using var tunnel = Tunnel("", hop);
        await Works(tunnel);
        var port = tunnel.LocalPort;
        proxy.Cut();
        await Task.Delay(500, Cancel);
        await Works(tunnel);
        Assert.Equal(port, tunnel.LocalPort);
    }

    [Fact]
    public void KnowsTheServersOfOpenSsh()
    {
        string[] lines =
        [
            "# comment", "", "db.example.com,10.0.0.1 ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIA== me@here", "[db.example.com]:2222 ssh-rsa AAAAB3NzaC1yc2E=",
            // ssh-keygen -H of the name hidden.example.com
            $"|1|c2FsdHNhbHRzYWx0c2FsdHNhbHQ=|{Convert.ToBase64String(System.Security.Cryptography.HMACSHA1.HashData(Encoding.ASCII.GetBytes("saltsaltsaltsaltsalt"), Encoding.ASCII.GetBytes("hidden.example.com")))} ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIQ==",
            "@revoked db.example.com ssh-rsa AAAA", "db.example.com ssh-rsa not-base64", "|1|broken|x ssh-rsa AAAA",
        ];
        Assert.Equal("ssh-ed25519", Assert.Single(HostKeys.ReadOpenSsh(lines, "DB.example.com", 22)).Type);
        Assert.Equal("ssh-rsa", Assert.Single(HostKeys.ReadOpenSsh(lines, "db.example.com", 2222)).Type);
        Assert.Single(HostKeys.ReadOpenSsh(lines, "10.0.0.1", 22));
        Assert.Single(HostKeys.ReadOpenSsh(lines, "hidden.example.com", 22));
        Assert.Empty(HostKeys.ReadOpenSsh(lines, "example.com", 22));
    }
}
