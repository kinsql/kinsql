using System.Net;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace KinSQL.Desktop.Ssh;

/// <summary>
/// A way to a database through one or more SSH servers. It has a port in this computer, that is the same while it
/// exists, also if it has to connect again.
/// </summary>
public sealed class SshTunnel : IAsyncDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(30);

    private readonly IReadOnlyList<SshHop> _hops;
    private readonly IReadOnlyList<string> _secrets;
    private readonly HostKeys _hosts;
    private readonly (string Host, int Port) _target;
    private readonly SemaphoreSlim _busy = new(1);
    private readonly List<(SshClient Client, ForwardedPortLocal Port)> _open = [];
    private volatile bool _broken = true;

    /// <param name="hops">In the order in which they are reached.</param>
    /// <param name="secrets">The password or the passphrase of each one. It can be empty.</param>
    public SshTunnel(IReadOnlyList<SshHop> hops, IReadOnlyList<string> secrets, HostKeys hosts, string host, int port)
    {
        if (hops.Count == 0 || hops.Count != secrets.Count) throw new ArgumentException("Each server needs its secret", nameof(secrets));
        (_hops, _secrets, _hosts, _target) = (hops, secrets, hosts, (host, port));
    }

    public string LocalHost => IPAddress.Loopback.ToString();

    /// <summary>Zero until it connects for the first time.</summary>
    public int LocalPort { get; private set; }

    /// <summary>Connects if it is not connected.</summary>
    /// <exception cref="UnknownHostException">The user has to say whether the server is trusted.</exception>
    public async Task EnsureAsync(CancellationToken cancel = default)
    {
        await _busy.WaitAsync(cancel);
        try
        {
            if (!_broken && _open.All(open => open.Client.IsConnected && open.Port.IsStarted)) return;
            await Task.Run(CloseAll, CancellationToken.None);
            try
            {
                for (var i = 0; i < _hops.Count; i++) await OpenAsync(i, cancel);
                _broken = false;
            }
            catch
            {
                await Task.Run(CloseAll, CancellationToken.None);
                throw;
            }
        }
        finally
        {
            _busy.Release();
        }
    }

    private async Task OpenAsync(int index, CancellationToken cancel)
    {
        var hop = _hops[index];
        var (host, port) = index == 0 ? (hop.Host, hop.Port) : (LocalHost, (int)_open[index - 1].Port.BoundPort);
        var info = new ConnectionInfo(host, port, hop.User, [.. await Task.Run(() => Login(hop, _secrets[index]), cancel)]) { Timeout = ConnectTimeout };
        // Only the types of key that are known, so that nobody can offer another one to look like a new server.
        var known = _hosts.Of(hop.Host, hop.Port);
        if (known.Count > 0)
        {
            foreach (var name in info.HostKeyAlgorithms.Keys.ToList())
            {
                if (!known.Any(key => key.Type == name || (key.Type == "ssh-rsa" && name is "rsa-sha2-512" or "rsa-sha2-256"))) info.HostKeyAlgorithms.Remove(name);
            }
        }

        var client = new SshClient(info) { KeepAliveInterval = KeepAlive };
        Exception? refused = null;
        client.HostKeyReceived += (_, e) =>
        {
            var key = HostKey.From(hop.Host, hop.Port, e.HostKey);
            e.CanTrust = known.Any(k => k.Type == key.Type && k.Key == key.Key);
            if (!e.CanTrust) refused = known.Count == 0 ? new UnknownHostException(key) : new ChangedHostException(key);
        };
        client.ErrorOccurred += (_, _) => _broken = true;
        try
        {
            await client.ConnectAsync(cancel);
            var isLast = index == _hops.Count - 1;
            var (toHost, toPort) = isLast ? _target : (_hops[index + 1].Host, _hops[index + 1].Port);
            var forward = new ForwardedPortLocal(LocalHost, isLast ? (uint)LocalPort : 0, toHost, (uint)toPort);
            client.AddForwardedPort(forward);
            forward.Start();
            _open.Add((client, forward));
            if (isLast) LocalPort = (int)forward.BoundPort;
        }
        catch (Exception)
        {
            client.Dispose();
            if (refused != null) throw refused;
            throw;
        }
    }

    private static IEnumerable<AuthenticationMethod> Login(SshHop hop, string secret)
    {
        switch (hop.Login)
        {
            case SshLogin.Key:
                return [new PrivateKeyAuthenticationMethod(hop.User, secret.Length > 0 ? new PrivateKeyFile(hop.KeyFile, secret) : new PrivateKeyFile(hop.KeyFile))];
            case SshLogin.Agent:
                return [new PrivateKeyAuthenticationMethod(hop.User, SshAgent.Keys())];
            default:
                var asked = new KeyboardInteractiveAuthenticationMethod(hop.User);
                asked.AuthenticationPrompt += (_, e) =>
                {
                    // Any other question, like a code, is left without an answer, so the server refuses.
                    foreach (var prompt in e.Prompts)
                    {
                        if (prompt.Request.Contains("password", StringComparison.OrdinalIgnoreCase)) prompt.Response = secret;
                    }
                };
                return [new PasswordAuthenticationMethod(hop.User, secret), asked];
        }
    }

    /// <summary>Whether a key file cannot be used without its passphrase.</summary>
    public static bool NeedsPassphrase(string keyFile)
    {
        try
        {
            new PrivateKeyFile(keyFile).Dispose();
            return false;
        }
        catch (SshPassPhraseNullOrEmptyException)
        {
            return true;
        }
        catch (Exception)
        {
            // The real problem is shown when it is used.
            return false;
        }
    }

    private void CloseAll()
    {
        // From the last one, because it goes through the others.
        for (var i = _open.Count - 1; i >= 0; i--)
        {
            try
            {
                _open[i].Port.Dispose();
                _open[i].Client.Dispose();
            }
            catch (Exception)
            {
                // It was already broken.
            }
        }
        _open.Clear();
        _broken = true;
    }

    public async ValueTask DisposeAsync()
    {
        await _busy.WaitAsync();
        await Task.Run(CloseAll);
        _busy.Release();
    }
}
