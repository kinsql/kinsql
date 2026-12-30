using System.Net;
using System.Net.Sockets;

namespace KinSQL.ProviderTests;

/// <summary>Stands between a session and its server, to make the network fail.</summary>
public sealed class FailingProxy : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<Socket> _sockets = [];
    private readonly TestServer _server;
    private volatile bool _silent;
    private volatile int _generation;
    private volatile int _forgotten = -1;

    public FailingProxy(TestServer server)
    {
        _server = server;
        _listener.Start();
        _ = AcceptAsync();
    }

    public TestServer Address => _server with { Host = "127.0.0.1", Port = ((IPEndPoint)_listener.LocalEndpoint).Port };

    /// <summary>Nothing passes any more, but the connections stay open, like when a cable is pulled out.</summary>
    public void GoSilent() => _silent = true;

    /// <summary>Nothing passes through the connections that are open, and later ones work.</summary>
    public void Forget() => _forgotten = ++_generation;

    /// <summary>Closes all the connections. Later ones work.</summary>
    public void Cut()
    {
        lock (_sockets)
        {
            foreach (var socket in _sockets) socket.Close(0);
            _sockets.Clear();
        }
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptSocketAsync();
                var server = new Socket(SocketType.Stream, ProtocolType.Tcp);
                lock (_sockets) _sockets.AddRange([client, server]);
                await server.ConnectAsync(_server.Host, _server.Port);
                _ = CopyAsync(client, server);
                _ = CopyAsync(server, client);
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // The test ended.
        }
    }

    private async Task CopyAsync(Socket from, Socket to)
    {
        var buffer = new byte[64 * 1024];
        var generation = _generation;
        try
        {
            while (await from.ReceiveAsync(buffer) is > 0 and var count)
            {
                while (_silent || generation < _forgotten) await Task.Delay(50);
                await to.SendAsync(buffer.AsMemory(0, count));
            }
            to.Shutdown(SocketShutdown.Send);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // Cut on purpose, or by the other side.
        }
    }

    public void Dispose()
    {
        _silent = false;
        _listener.Dispose();
        Cut();
    }
}
