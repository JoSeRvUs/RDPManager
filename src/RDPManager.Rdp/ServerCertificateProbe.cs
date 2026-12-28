using System.Buffers.Binary;
using System.Net.Security;
using System.Security.Authentication;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RDPManager.Rdp;

/// <summary>What the pre-connection identity check found.</summary>
public sealed record ServerIdentityResult
{
    public X509Certificate2? Certificate { get; init; }

    public bool IsVerified { get; init; }

    public IReadOnlyList<string> Problems { get; init; } = [];

    public string? Thumbprint { get; init; }

    /// <summary>
    /// The server offers Network Level Authentication and accepts it without negotiating first, so the engine can be
    /// told to insist on it (<see cref="RDPManager.Core.Providers.PreparedConnection.RequireNla"/>).
    /// </summary>
    public bool CanRequireNla { get; init; }

    /// <summary>Why there is no certificate (unreachable, no TLS offered...). Such a computer must not be connected to.</summary>
    public string? NotChecked { get; init; }

    /// <summary>Something accepted the connection, so a missing certificate is not a network problem.</summary>
    public bool Answered { get; init; }
}

/// <summary>
/// Verifies a server's identity before the engine connects: an RDP negotiation request (MS-RDPBCGR 2.2.1.1), a TLS handshake,
/// then Windows' certificate validation. Nothing is sent after the handshake.
/// </summary>
public static class ServerCertificateProbe
{
    private const uint ProtocolSsl = 0x1;
    private const uint ProtocolHybrid = 0x2;
    private const uint ProtocolHybridEx = 0x8;

    public static async Task<ServerIdentityResult> CheckAsync(string connectAddress, int port, string serverName, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(connectAddress);
        ArgumentNullException.ThrowIfNull(serverName);
        using var cts = new CancellationTokenSource(timeout);
        var answered = false;
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(connectAddress.Trim('[', ']'), port, cts.Token).ConfigureAwait(false);
            answered = true;
            var stream = tcp.GetStream();

            // TPKT + X.224 Connection Request + RDP_NEG_REQ (TLS | CredSSP | CredSSP early user auth).
            byte[] request = [0x03, 0x00, 0x00, 0x13, 0x0E, 0xE0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x08, 0x00, 0x0B, 0x00, 0x00, 0x00];
            await stream.WriteAsync(request, cts.Token).ConfigureAwait(false);

            var header = new byte[4];
            await stream.ReadExactlyAsync(header, cts.Token).ConfigureAwait(false);
            var length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2));
            if (header[0] != 0x03 || length < 11 || length > 512)
            {
                return new ServerIdentityResult { Answered = answered, NotChecked = "no Remote Desktop answer" };
            }

            var body = new byte[length - 4];
            await stream.ReadExactlyAsync(body, cts.Token).ConfigureAwait(false);

            // body: LI, 0xD0 (CC), DST-REF(2), SRC-REF(2), class, then RDP_NEG_RSP/FAILURE (type, flags, length(2), value(4)).
            if (body.Length < 15 || body[1] != 0xD0)
            {
                return new ServerIdentityResult { Answered = answered, NotChecked = "legacy RDP security only" };
            }

            var negotiation = body.AsSpan(7);
            if (negotiation[0] != 0x02)
            {
                return new ServerIdentityResult { Answered = answered, NotChecked = BinaryPrimitives.ReadUInt32LittleEndian(negotiation[4..]) switch
                {
                    2 => "legacy RDP security only", // SSL_NOT_ALLOWED_BY_SERVER
                    3 => "no server certificate",                         // SSL_CERT_NOT_ON_SERVER
                    var code => $"TLS refused (code {code})",
                } };
            }

            var selected = BinaryPrimitives.ReadUInt32LittleEndian(negotiation[4..]);
            if ((selected & (ProtocolSsl | ProtocolHybrid | ProtocolHybridEx)) == 0)
            {
                return new ServerIdentityResult { Answered = answered, NotChecked = "legacy RDP security only" };
            }

            X509Certificate2? certificate = null;
            var errors = SslPolicyErrors.None;
            var chainProblems = new List<string>();
            using var tls = new SslStream(stream, leaveInnerStreamOpen: false);
            await tls.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                    RemoteCertificateValidationCallback = (_, cert, chain, policyErrors) =>
                    {
                        certificate = cert is null ? null : new X509Certificate2(cert);
                        errors = policyErrors;
                        if (chain is not null)
                        {
                            chainProblems.AddRange(chain.ChainStatus.Where(s => s.Status != X509ChainStatusFlags.NoError).Select(s => Describe(s.Status, s.StatusInformation)));
                        }

                        return true; // the app decides; nothing is sent over this connection
                    },
                },
                cts.Token).ConfigureAwait(false);

            if (certificate is null)
            {
                return new ServerIdentityResult { Answered = answered, NotChecked = "no server certificate" };
            }

            var problems = new List<string>();
            if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
            {
                problems.Add($"Issued to {certificate.GetNameInfo(X509NameType.DnsName, forIssuer: false)}, not {serverName}");
            }

            if (errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors))
            {
                problems.AddRange(chainProblems.Distinct());
            }

            var thumbprint = Convert.ToHexString(certificate.GetCertHash(HashAlgorithmName.SHA256));
            var offersNla = (selected & (ProtocolHybrid | ProtocolHybridEx)) != 0;
            return new ServerIdentityResult
            {
                Answered = true,
                Certificate = certificate,
                IsVerified = errors == SslPolicyErrors.None,
                Problems = problems,
                Thumbprint = thumbprint,
                CanRequireNla = offersNla && await AcceptsDirectTlsAsync(connectAddress, port, serverName, thumbprint, cts.Token).ConfigureAwait(false),
            };
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException or AuthenticationException or EndOfStreamException)
        {
            return new ServerIdentityResult { Answered = answered, NotChecked = ex is OperationCanceledException ? "timeout" : ex.Message };
        }
    }

    /// <summary>
    /// Insisting on NLA means starting TLS without the RDP negotiation (MS-RDPBCGR 5.4.2.2). Some gateways and load balancers
    /// don't accept that, so it is tried before it is required.
    /// </summary>
    private static async Task<bool> AcceptsDirectTlsAsync(string connectAddress, int port, string serverName, string expectedThumbprint, CancellationToken token)
    {
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(connectAddress.Trim('[', ']'), port, token).ConfigureAwait(false);
            using var tls = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
            await tls.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                    // Only the certificate that was just checked is accepted.
                    RemoteCertificateValidationCallback = (_, cert, _, _) =>
                        string.Equals(cert?.GetCertHashString(HashAlgorithmName.SHA256), expectedThumbprint, StringComparison.OrdinalIgnoreCase),
                },
                token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException or AuthenticationException)
        {
            return false;
        }
    }

    private static string Describe(X509ChainStatusFlags status, string information) => status switch
    {
        X509ChainStatusFlags.UntrustedRoot or X509ChainStatusFlags.PartialChain => "Untrusted issuer",
        X509ChainStatusFlags.NotTimeValid => "Expired or not yet valid",
        X509ChainStatusFlags.Revoked => "Revoked",
        X509ChainStatusFlags.NotValidForUsage => "Not valid for servers",
        _ => string.IsNullOrWhiteSpace(information) ? status.ToString() : information.Trim(),
    };
}
