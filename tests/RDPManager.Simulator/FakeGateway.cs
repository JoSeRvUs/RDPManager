using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace RDPManager.Simulator;

/// <summary>What a client told the gateway: how it signed in, and where it wants to go.</summary>
public sealed record GatewayVisit(string Request, string? Token, string? Target);

/// <summary>
/// A Remote Desktop gateway that signs in with a token (MS-TSGU, HTTP transport over a WebSocket, "PAA cookie"), as
/// CyberArk's Secure Infrastructure Access runs one. It passes the session on to the computer it was given, whatever
/// computer the client asks for; without one it refuses the channel.
/// </summary>
public sealed class FakeGateway : IAsyncDisposable
{
    private const ushort Handshake = 1, HandshakeAnswer = 2, TunnelCreate = 4, TunnelAnswer = 5, TunnelAuth = 6, TunnelAuthAnswer = 7,
        ChannelCreate = 8, ChannelAnswer = 9, Data = 10, CloseChannel = 16, CloseChannelAnswer = 17;

    private const uint ProxyAccessDenied = 0x800759DB; // E_PROXY_NAP_ACCESSDENIED

    /// <summary>Windows' client drops the connection at packets above about 24 KB (measured 2026-12-28).</summary>
    private const int MaxDataLength = 8 * 1024;

    private readonly TcpListener _listener;
    private readonly X509Certificate2 _certificate = TestCertificates.Create("gateway.contoso.example");
    private readonly CancellationTokenSource _stop = new();
    private readonly string _token;
    private readonly (string Host, int Port)? _relayTo;
    private readonly Task _accepting;

    public FakeGateway(string token, (string Host, int Port)? relayTo, IPAddress address)
    {
        _token = token;
        _relayTo = relayTo;
        _listener = new TcpListener(address, 0);
        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public ConcurrentQueue<GatewayVisit> Visits { get; } = new();

    public ConcurrentQueue<string> Faults { get; } = new();

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _accepting;
        _certificate.Dispose();
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = Task.Run(() => ServeAsync(client));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // stopped
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            using var _ = client;
            client.NoDelay = true;
            await using var tls = new SslStream(client.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate }, _stop.Token);
            var request = await ReadHeadersAsync(tls);
            var key = Header(request, "Sec-WebSocket-Key");
            var line = request.Split("\r\n", 2)[0];
            if (key is null)
            {
                Visits.Enqueue(new GatewayVisit(line, null, null));
                await tls.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), _stop.Token);
                return;
            }

#pragma warning disable CA5350 // the WebSocket handshake is defined with SHA-1 (RFC 6455)
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
#pragma warning restore CA5350
            await tls.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), _stop.Token);
            using var socket = WebSocket.CreateFromStream(tls, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.Zero });
            await TunnelAsync(socket, line);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or WebSocketException or System.Security.Authentication.AuthenticationException)
        {
            Faults.Enqueue($"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private async Task TunnelAsync(WebSocket socket, string line)
    {
        string? token = null;
        using var sending = new SemaphoreSlim(1, 1);
        using var target = new TcpClient { NoDelay = true };
        Task? relaying = null;
        var received = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(), _stop.Token);
            if (part.MessageType == WebSocketMessageType.Close)
            {
                Faults.Enqueue($"the client closed the tunnel: {socket.CloseStatus} {socket.CloseStatusDescription}");
                break;
            }

            received.Write(buffer, 0, part.Count);

            // Packets: type (2), reserved (2), length (4, with this header), content.
            while (received.Length >= 8)
            {
                var all = received.GetBuffer().AsMemory(0, (int)received.Length);
                var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(all.Span[4..]);
                if (length < 8 || all.Length < length)
                {
                    break;
                }

                var type = BinaryPrimitives.ReadUInt16LittleEndian(all.Span);
                var body = all[8..length].ToArray();
                var rest = all[length..].ToArray();
                received = new MemoryStream();
                received.Write(rest);

                switch (type)
                {
                    case Handshake:
                        await SendAsync(HandshakeAnswer, [0, 0, 0, 0, 1, 0, 0, 0, 2, 0]); // ok, version 1.0, extended auth: PAA cookie
                        break;
                    case TunnelCreate:
                        var hasToken = body.Length > 10 && BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(4)) == 1;
                        token = hasToken ? Text(body.AsSpan(8)) : null;
                        if (token != _token)
                        {
                            Visits.Enqueue(new GatewayVisit(line, token, null));
                            await SendAsync(TunnelAnswer, [0, 0, .. Number(ProxyAccessDenied), 0, 0, 0, 0]);
                            return;
                        }

                        await SendAsync(TunnelAnswer, [0, 0, 0, 0, 0, 0, 3, 0, 0, 0, .. Number(1), .. Number(2)]); // ok, tunnel id, capabilities
                        break;
                    case TunnelAuth:
                        await SendAsync(TunnelAuthAnswer, [0, 0, 0, 0, 3, 0, 0, 0, .. Number(0x80000000), .. Number(0)]); // ok, every redirection, no idle limit
                        break;
                    case ChannelCreate:
                        var port = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(2));
                        Visits.Enqueue(new GatewayVisit(line, token, $"{Text(body.AsSpan(6))}:{port}"));
                        if (_relayTo is not { } to)
                        {
                            await SendAsync(ChannelAnswer, [.. Number(ProxyAccessDenied), 0, 0, 0, 0]);
                            return;
                        }

                        await target.ConnectAsync(to.Host, to.Port, _stop.Token);
                        await SendAsync(ChannelAnswer, [0, 0, 0, 0, 1, 0, 0, 0, .. Number(1)]);
                        relaying = RelayAsync(target.GetStream());
                        break;
                    case Data:
                        var size = BinaryPrimitives.ReadUInt16LittleEndian(body);
                        await target.GetStream().WriteAsync(body.AsMemory(2, size), _stop.Token);
                        break;
                    case CloseChannel:
                        Faults.Enqueue($"the client closed the channel: {Convert.ToHexString(body)}");
                        await SendAsync(CloseChannelAnswer, [0, 0, 0, 0]);
                        return;
                }
            }
        }

        if (relaying is not null)
        {
            target.Close();
            await relaying;
        }

        async Task RelayAsync(NetworkStream from)
        {
            var bytes = new byte[MaxDataLength];
            try
            {
                while (await from.ReadAsync(bytes, _stop.Token) is > 0 and var count)
                {
                    await SendAsync(Data, [.. BitConverter.GetBytes((ushort)count), .. bytes.AsSpan(0, count)]);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or WebSocketException or ObjectDisposedException)
            {
                Faults.Enqueue($"relay: {ex.Message}");
            }
        }

        async Task SendAsync(ushort type, byte[] content)
        {
            var packet = new byte[8 + content.Length];
            BinaryPrimitives.WriteUInt16LittleEndian(packet, type);
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), (uint)packet.Length);
            content.CopyTo(packet, 8);
            await sending.WaitAsync(_stop.Token);
            try
            {
                await socket.SendAsync(packet, WebSocketMessageType.Binary, endOfMessage: true, _stop.Token);
            }
            finally
            {
                sending.Release();
            }
        }
    }

    private static byte[] Number(uint value) => BitConverter.GetBytes(value);

    /// <summary>A length in bytes (2), then UTF-16.</summary>
    private static string Text(ReadOnlySpan<byte> field) =>
        Encoding.Unicode.GetString(field.Slice(2, BinaryPrimitives.ReadUInt16LittleEndian(field))).TrimEnd('\0');

    private static string? Header(string request, string name) =>
        request.Split("\r\n").Select(l => l.Split(':', 2)).FirstOrDefault(l => l.Length == 2 && l[0].Equals(name, StringComparison.OrdinalIgnoreCase))?[1].Trim();

    private async Task<string> ReadHeadersAsync(Stream stream)
    {
        var text = new StringBuilder();
        var one = new byte[1];
        while (text.Length < 16384 && !text.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            await stream.ReadExactlyAsync(one, _stop.Token);
            text.Append((char)one[0]);
        }

        return text.ToString();
    }
}
