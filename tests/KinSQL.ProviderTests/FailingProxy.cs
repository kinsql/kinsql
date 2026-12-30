using System.Net;
using System.Net.Sockets;

namespace KinSQL.ProviderTests;

/// <summary>Stands between a session and its server, to make the network fail.</summary>
public sealed class FailingProxy : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<Socket> _sockets = [];
    private readonly List<Socket> _old = [];
    private readonly TestServer _server;
    private volatile bool _silent;
    private volatile int _generation;
    private volatile int _forgotten = -1;
    private int _requests;
    private bool _dropsAnswer;
    private volatile bool _cutsAtAnswer;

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
    public void Forget()
    {
        _forgotten = ++_generation;
        lock (_sockets)
        {
            _old.AddRange(_sockets);
            _sockets.Clear();
        }
    }

    /// <summary>Closes the connections of <see cref="Forget"/>.</summary>
    public void CutForgotten()
    {
        lock (_sockets)
        {
            foreach (var socket in _old) socket.Close(0);
            _old.Clear();
        }
    }

    /// <summary>Closes all the connections at one of the next things that are sent to the server. Later ones work.</summary>
    /// <param name="request">Which one, from 1.</param>
    /// <param name="arrives">Whether the server receives it, and does it, but its answer is lost.</param>
    public void CutAt(int request, bool arrives) => (_dropsAnswer, _cutsAtAnswer, _requests) = (arrives, false, request);

    /// <summary>Whether the last <see cref="CutAt"/> is still waiting.</summary>
    public bool IsWaitingToCut => Volatile.Read(ref _requests) > 0 || _cutsAtAnswer;

    /// <summary>The goodbye of a connection has no answer, so the cut could be left for the next one.</summary>
    public void DoNotCut() => (_requests, _cutsAtAnswer) = (0, false);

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
                _ = CopyAsync(client, server, true);
                _ = CopyAsync(server, client, false);
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // The test ended.
        }
    }

    private async Task CopyAsync(Socket from, Socket to, bool isRequest)
    {
        var buffer = new byte[64 * 1024];
        var generation = _generation;
        try
        {
            while (await from.ReceiveAsync(buffer) is > 0 and var count)
            {
                while (_silent || generation < _forgotten) await Task.Delay(50);
                if (isRequest && Volatile.Read(ref _requests) > 0 && Interlocked.Decrement(ref _requests) == 0)
                {
                    if (_dropsAnswer) _cutsAtAnswer = true;
                    else
                    {
                        Cut();
                        return;
                    }
                }
                if (!isRequest && _cutsAtAnswer)
                {
                    _cutsAtAnswer = false;
                    Cut();
                    return;
                }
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
        CutForgotten();
    }
}
