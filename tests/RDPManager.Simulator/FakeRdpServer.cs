using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace RDPManager.Simulator;

/// <summary>How the fake server behaves. Every value is one fault (or one kind of server) a client can meet.</summary>
public enum ServerBehavior
{
    /// <summary>A healthy Windows server up to the sign-in: NLA offered, direct TLS accepted.</summary>
    Nla,

    /// <summary>NLA offered, but only after a negotiation (some gateways and load balancers).</summary>
    NlaWithoutDirectTls,

    /// <summary>TLS without NLA.</summary>
    TlsOnly,

    /// <summary>Old RDP security without a certificate.</summary>
    LegacyOnly,

    /// <summary>Answers the negotiation with a failure code.</summary>
    RefuseNegotiation,

    /// <summary>Accepts the connection and never answers.</summary>
    Silent,

    /// <summary>Closes every connection at once.</summary>
    CloseImmediately,

    /// <summary>Answers with something that is not RDP.</summary>
    Garbage,

    /// <summary>Announces a longer answer than it sends, then closes.</summary>
    Truncated,

    /// <summary>Announces an absurdly long answer.</summary>
    OversizedLength,

    /// <summary>Negotiates TLS, then never finishes the handshake.</summary>
    StalledTls,

    /// <summary>
    /// Attack: looks like an NLA server to the first visitor (the app's identity check), then presents another
    /// certificate and negotiates NLA away.
    /// </summary>
    SwitchAndDowngrade,
}

/// <summary>What one client connection did.</summary>
public sealed record ServerVisit(int Number, bool Negotiated, string? Certificate, string FirstData);

/// <summary>
/// The server side of an RDP connection up to the point where a password would be sent. Good for testing everything
/// the client decides before that: reachability, protocol faults, certificates and downgrade attempts.
/// </summary>
public sealed class FakeRdpServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly ServerBehavior _behavior;
    private readonly X509Certificate2 _certificate;
    private readonly X509Certificate2 _otherCertificate = TestCertificates.Create("impostor");
    private readonly Task _loop;
    private int _visits;

    public FakeRdpServer(ServerBehavior behavior, X509Certificate2? certificate = null, IPAddress? address = null, int port = 0)
    {
        _behavior = behavior;
        _certificate = certificate ?? TestCertificates.Create("localhost");
        _listener = new TcpListener(address ?? IPAddress.Loopback, port);
        _listener.Start();
        _loop = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public ConcurrentQueue<ServerVisit> Visits { get; } = new();

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        await _loop.ConfigureAwait(false);
        _listener.Dispose();
        _certificate.Dispose();
        _otherCertificate.Dispose();
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        var clients = new List<Task>();
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                clients.Add(ServeAsync(client, Interlocked.Increment(ref _visits)));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException || (ex is InvalidOperationException && _stop.IsCancellationRequested))
        {
            // Stopped.
        }

        await Task.WhenAll(clients).ConfigureAwait(false);
    }

    private async Task ServeAsync(TcpClient client, int number)
    {
        using var connection = client;
        var negotiated = false;
        string? shown = null;
        var firstData = "nothing";
        try
        {
            var token = _stop.Token;
            var stream = client.GetStream();
            switch (_behavior)
            {
                case ServerBehavior.CloseImmediately:
                    return;
                case ServerBehavior.Silent:
                    await Task.Delay(Timeout.Infinite, token).ConfigureAwait(false);
                    return;
            }

            var first = new byte[1];
            if (await client.Client.ReceiveAsync(first, SocketFlags.Peek, token).ConfigureAwait(false) == 0)
            {
                return;
            }

            negotiated = first[0] == 0x03; // TPKT; 0x16 would be a TLS handshake ("direct approach")
            if (negotiated)
            {
                await ReadPacketAsync(stream, token).ConfigureAwait(false);
                await stream.WriteAsync(Answer(number), token).ConfigureAwait(false);
                if (_behavior is ServerBehavior.LegacyOnly or ServerBehavior.RefuseNegotiation or ServerBehavior.Garbage
                    or ServerBehavior.Truncated or ServerBehavior.OversizedLength)
                {
                    return;
                }

                if (_behavior == ServerBehavior.StalledTls)
                {
                    await Task.Delay(Timeout.Infinite, token).ConfigureAwait(false);
                }
            }
            else if (_behavior == ServerBehavior.NlaWithoutDirectTls)
            {
                return;
            }

            var certificate = _behavior == ServerBehavior.SwitchAndDowngrade && number > 1 ? _otherCertificate : _certificate;
            using var tls = new SslStream(stream);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, token).ConfigureAwait(false);
            shown = certificate.GetNameInfo(X509NameType.DnsName, forIssuer: false);
            var buffer = new byte[4096];
            var read = await tls.ReadAsync(buffer, token).ConfigureAwait(false);
            firstData = read == 0 ? "nothing" : buffer[0] switch
            {
                0x30 => "NLA",
                0x03 => "session setup without NLA",
                _ => "unknown",
            };
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or AuthenticationException or EndOfStreamException)
        {
            // The client left or the server was stopped: recorded below.
        }
        finally
        {
            Visits.Enqueue(new ServerVisit(number, negotiated, shown, firstData));
        }
    }

    private static async Task ReadPacketAsync(NetworkStream stream, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        await stream.ReadExactlyAsync(new byte[Math.Max(0, BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2)) - 4)], token).ConfigureAwait(false);
    }

    private byte[] Answer(int number) => _behavior switch
    {
        ServerBehavior.TlsOnly => Response(0x02, 1),
        ServerBehavior.LegacyOnly => [0x03, 0x00, 0x00, 0x0B, 0x06, 0xD0, 0x00, 0x00, 0x12, 0x34, 0x00],
        ServerBehavior.RefuseNegotiation => Response(0x03, 5), // HYBRID_REQUIRED_BY_SERVER
        ServerBehavior.Garbage => "HTTP/1.1 400 Bad Request\r\n\r\n"u8.ToArray(),
        ServerBehavior.Truncated => [0x03, 0x00, 0x00, 0x13, 0x0E],
        ServerBehavior.OversizedLength => [0x03, 0x00, 0xFF, 0xFF, 0x0E, 0xD0],
        ServerBehavior.SwitchAndDowngrade when number > 1 => Response(0x02, 1),
        _ => Response(0x02, 2),
    };

    /// <summary>X.224 Connection Confirm with RDP_NEG_RSP (2) or RDP_NEG_FAILURE (3), MS-RDPBCGR 2.2.1.2.</summary>
    private static byte[] Response(byte type, byte value) =>
        [0x03, 0x00, 0x00, 0x13, 0x0E, 0xD0, 0x00, 0x00, 0x12, 0x34, 0x00, type, 0x00, 0x08, 0x00, value, 0x00, 0x00, 0x00];
}
