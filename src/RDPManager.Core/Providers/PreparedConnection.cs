using RDPManager.Core.Connections;

namespace RDPManager.Core.Providers;

/// <summary>
/// A ready-to-connect session. Holds the secret (or PSM ticket) only until <see cref="Dispose"/>, which zeroes it. Never log
/// or persist an instance.
/// </summary>
public sealed class PreparedConnection : IDisposable
{
    private char[]? _secret;

    public required string Server { get; init; }

    /// <summary>Address the app resolved for <see cref="Server"/> (the engine connects here; the name stays the server's identity).</summary>
    public string? ConnectAddress { get; init; }
    public int Port { get; init; } = 3389;
    public string? UserName { get; init; }
    public string? Domain { get; init; }

    /// <summary>Program to start on connect (RDP "alternate shell"); carries the one-time ticket for PSM sessions.</summary>
    public string? StartProgram { get; init; }

    /// <summary>The user accepted an unverified server identity for this attempt (our own certificate dialog).</summary>
    public bool TrustServerIdentity { get; init; }

    /// <summary>
    /// The server supports Network Level Authentication, so the engine must insist on it: a machine that takes over after the
    /// identity check can't talk the client down to plain TLS and collect the password.
    /// </summary>
    public bool RequireNla { get; init; }

    /// <summary>
    /// Signs in with the one-time ticket in <see cref="StartProgram"/> (CyberArk PSM): no password, and no CredSSP, which
    /// such tickets don't support. Never set with <see cref="RequireNla"/>.
    /// </summary>
    public bool SignInByTicket { get; init; }

    /// <summary>
    /// Token for the Remote Desktop gateway in <see cref="Settings"/> (an .rdp file's "gatewayaccesstoken"); the gateway
    /// then asks for no password. Null: the gateway gets the session's own sign-in.
    /// </summary>
    public string? GatewayToken { get; init; }

    /// <summary>Initial remote desktop size in pixels (0 = engine default; the window size follows after sign-in).</summary>
    public int DesktopWidth { get; init; }

    public int DesktopHeight { get; init; }

    public required ConnectionSettings Settings { get; init; }

    public ReadOnlySpan<char> Secret => _secret;

    public void SetSecret(ReadOnlySpan<char> secret)
    {
        ClearSecret();
        _secret = secret.ToArray();
    }

    public void Dispose() => ClearSecret();

    public override string ToString() => $"{Server}:{Port} (secret: ***)";

    private void ClearSecret()
    {
        if (_secret is null)
        {
            return;
        }

        Array.Clear(_secret);
        _secret = null;
    }
}
