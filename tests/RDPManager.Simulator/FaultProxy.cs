using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace RDPManager.Simulator;

/// <summary>
/// A TCP proxy in front of a real Remote Desktop host that can break the network on command: cut the cable, freeze the
/// line, refuse new connections, add delay.
/// </summary>
public sealed class FaultProxy : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly string _targetHost;
    private readonly int _targetPort;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<int, (Socket Client, Socket Target)> _open = new();
    private readonly Task _loop;
    private volatile TaskCompletionSource? _frozen;
    private volatile bool _refusing;
    private volatile int _delay;
    private int _next;

    public FaultProxy(string targetHost, int targetPort, IPAddress? address = null, int port = 0)
    {
        _targetHost = targetHost;
        _targetPort = targetPort;
        _listener = new TcpListener(address ?? IPAddress.Loopback, port);
        _listener.Start();
        _loop = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public int OpenConnections => _open.Count;

    /// <summary>Connections accepted so far (a reconnect shows up here).</summary>
    public int TotalConnections => _next;

    /// <summary>Drops every open connection, as when a cable is pulled and the TCP connection is reset.</summary>
    public void Cut()
    {
        foreach (var (client, target) in _open.Values)
        {
            Reset(client);
            Reset(target);
        }
    }

    /// <summary>Connections stay open but no data passes, as on a dead Wi-Fi link.</summary>
    public void Freeze() => _frozen ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Resume()
    {
        var frozen = _frozen;
        _frozen = null;
        frozen?.TrySetResult();
    }

    /// <summary>New connections are dropped at once, as when the server is down.</summary>
    public bool Refusing
    {
        get => _refusing;
        set => _refusing = value;
    }

    /// <summary>Extra delay per direction in milliseconds.</summary>
    public int DelayMilliseconds
    {
        get => _delay;
        set => _delay = Math.Max(0, value);
    }

    /// <summary>One text command, as sent by the end-to-end test: cut, freeze, resume, refuse, accept, delay N, count.</summary>
    public string Execute(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        switch (parts.FirstOrDefault())
        {
            case "cut":
                Cut();
                break;
            case "freeze":
                Freeze();
                break;
            case "resume":
                Resume();
                break;
            case "refuse":
                Refusing = true;
                break;
            case "accept":
                Refusing = false;
                break;
            case "delay" when parts.Length == 2 && int.TryParse(parts[1], out var delay):
                DelayMilliseconds = delay;
                break;
            case "count":
                return TotalConnections.ToString(System.Globalization.CultureInfo.InvariantCulture);
            default:
                return "unknown command";
        }

        return "ok";
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        Resume();
        Cut();
        await _loop.ConfigureAwait(false);
        _listener.Dispose();
        _stop.Dispose();
    }

    /// <summary>Takes the socket, not the TcpClient: that one loses its socket when it is closed at the same moment.</summary>
    private static void Reset(Socket socket)
    {
        try
        {
            socket.LingerState = new LingerOption(enable: true, seconds: 0); // RST instead of FIN
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // Already closed.
        }

        socket.Dispose();
    }

    private async Task AcceptAsync()
    {
        var pumps = new List<Task>();
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                var id = Interlocked.Increment(ref _next);
                if (_refusing)
                {
                    Reset(client.Client);
                    continue;
                }

                pumps.Add(ForwardAsync(id, client));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException || (ex is InvalidOperationException && _stop.IsCancellationRequested))
        {
            // Stopped.
        }

        await Task.WhenAll(pumps).ConfigureAwait(false);
    }

    private async Task ForwardAsync(int id, TcpClient client)
    {
        using var target = new TcpClient();
        using (client)
        {
            try
            {
                client.NoDelay = target.NoDelay = true;
                await target.ConnectAsync(_targetHost, _targetPort, _stop.Token).ConfigureAwait(false);
                _open[id] = (client.Client, target.Client);
                var up = PumpAsync(client.GetStream(), target.GetStream());
                var down = PumpAsync(target.GetStream(), client.GetStream());
                await Task.WhenAny(up, down).ConfigureAwait(false);
                client.Dispose();
                target.Dispose();
                await Task.WhenAll(up, down).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
            {
                // One side is gone.
            }
            finally
            {
                _open.TryRemove(id, out _);
            }
        }
    }

    private async Task PumpAsync(NetworkStream from, NetworkStream to)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            int read;
            while ((read = await from.ReadAsync(buffer, _stop.Token).ConfigureAwait(false)) > 0)
            {
                if (_frozen is { } frozen)
                {
                    await frozen.Task.ConfigureAwait(false);
                }

                if (_delay > 0)
                {
                    await Task.Delay(_delay, _stop.Token).ConfigureAwait(false);
                }

                await to.WriteAsync(buffer.AsMemory(0, read), _stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // Cut or closed.
        }
    }
}
