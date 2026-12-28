using RDPManager.Core.Connections;
using RDPManager.Core.Providers;
using RDPManager.Core.Sessions;
using RDPManager.Desktop.Services;
using RDPManager.Rdp;
using Serilog;

namespace RDPManager.Desktop.ViewModels;

/// <summary>Connecting one session: find the computer, check its identity, then start the engine.</summary>
public sealed partial class MainViewModel
{
    private static readonly TimeSpan IdentityTimeout = TimeSpan.FromSeconds(15);       // a slow VPN must still work
    private static readonly TimeSpan RestoreIdentityTimeout = TimeSpan.FromSeconds(6); // there is another attempt

    private static readonly TimeSpan PortTimeout = TimeSpan.FromSeconds(3);

    private const int MaxRestoreAttempts = 20; // as Windows' own client

    private readonly SessionServices _services;

    /// <summary>The sign-in of every open session, so a lost one is restored without asking. Only in memory, encrypted.</summary>
    private readonly Dictionary<Guid, SignIn> _signIns = [];

    private sealed record SignIn(string UserName, string? Domain, ProtectedSecret Secret);

    /// <summary>User name and domain of the latest attempt per session, to prefill the prompt after a refused sign-in. Never the password.</summary>
    private readonly Dictionary<Guid, (string UserName, string? Domain)> _lastAttempts = [];

    /// <summary>Size of the session area in pixels (set by the window), so a session starts at the right resolution.</summary>
    internal Func<Avalonia.PixelSize>? SessionAreaPixels { get; set; }

    private async Task StartSessionAsync(SessionViewModel session, ConnectionEntry entry, string userName, string? domain, string password)
    {
        var settings = Library.ResolveSettings(Library.FindConnection(entry.Id) ?? entry, AppDefaults);
        var gateway = string.IsNullOrWhiteSpace(settings.GatewayHost) ? null : settings.GatewayHost;
        string? address = null;
        ServerIdentityResult? identity = null;
        var state = ServerIdentityState.NotChecked;

        // Behind a gateway the local network knows nothing about the computer, and the engine refuses servers it can't
        // verify.
        if (gateway is null)
        {
            session.MarkPreparing("Looking up host...");
            address = await FindAddressAsync(entry.Host);
            if (!IsPreparing(session))
            {
                return; // closed or cancelled meanwhile
            }

            session.MarkPreparing("Checking certificate...");
            identity = await _services.CheckIdentity(address ?? entry.Host, entry.Port, entry.Host, IdentityTimeout);
            if (!IsPreparing(session))
            {
                return;
            }

            if (await DecideIdentityAsync(session, entry, settings, identity, nameFound: address is not null || System.Net.IPAddress.TryParse(entry.Host, out _)) is not { } decided)
            {
                return; // refused: the session shows why
            }

            state = decided;
            if (!IsPreparing(session))
            {
                return;
            }
        }

        session.MarkPreparing("Connecting...");
        KeepSignIn(session, new SignIn(userName, domain, new ProtectedSecret(password)));
        StartEngine(session, entry, settings, address, identity, state, identity?.CanRequireNla ?? false);
    }

    /// <summary>
    /// Restores a lost session: finds the computer again (its address may have changed), makes sure it is the same one, signs
    /// in again. Waits for a computer that is away. Never asks anything.
    /// </summary>
    internal async Task RestoreSessionAsync(SessionViewModel session, CancellationToken cancellation)
    {
        bool Cancelled() => cancellation.IsCancellationRequested || !Sessions.Contains(session) || session.State != SessionState.Reconnecting;

        while (!Cancelled())
        {
            var attempt = session.RestoreAttempt + 1;
            if (attempt > MaxRestoreAttempts || session.Security is not { } before)
            {
                session.MarkFailed(session.ErrorText is { Length: > 0 } cause ? $"Reconnect failed: {cause}" : "Reconnect failed");
                return;
            }

            session.MarkRestoring(attempt);
            Log.Information("Session {SessionId}: restoring, attempt {Attempt}", session.SessionId, attempt);
            try
            {
                await _services.Delay(TimeSpan.FromSeconds(Math.Min(attempt - 1, 5)), cancellation);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (Cancelled())
            {
                return;
            }

            var entry = session.Entry;
            if (session.Security.IsThroughCyberArk)
            {
                // The ticket or token is spent: a new one, without asking anything.
                if (await StartCyberArkSessionAsync(session, interactive: false, () => !Cancelled()) == CyberArkStart.Unreachable)
                {
                    continue; // not back yet
                }

                return;
            }

            string? address = null;
            ServerIdentityResult? identity = null;
            var state = before.Identity;
            if (before.Gateway is null)
            {
                address = await FindAddressAsync(entry.Host);
                if (Cancelled())
                {
                    return;
                }

                identity = await _services.CheckIdentity(address ?? entry.Host, entry.Port, entry.Host, RestoreIdentityTimeout);
                if (Cancelled())
                {
                    return;
                }

                if (identity.Certificate is null)
                {
                    continue; // not back yet
                }

                if (identity.IsVerified)
                {
                    state = ServerIdentityState.Verified;
                }
                else if (!string.Equals(identity.Thumbprint, before.Thumbprint, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warning("Session {SessionId}: {Host} came back with another certificate, not signing in", session.SessionId, entry.Host);
                    session.MarkFailed("Connection lost, certificate changed");
                    return;
                }
            }

            var settings = Library.ResolveSettings(Library.FindConnection(entry.Id) ?? entry, AppDefaults);
            StartEngine(session, entry, settings, address, identity, state, before.NlaEnforced || (identity?.CanRequireNla ?? false));
            return; // a failure comes back here through the session's disconnect
        }
    }

    private void KeepSignIn(SessionViewModel session, SignIn signIn)
    {
        ForgetSignIn(session);
        _signIns[session.SessionId] = signIn;
    }

    private void ForgetSignIn(SessionViewModel session)
    {
        if (_signIns.Remove(session.SessionId, out var signIn))
        {
            signIn.Secret.Dispose();
        }
    }

    private void StartEngine(
        SessionViewModel session, ConnectionEntry entry, ConnectionSettings settings, string? address, ServerIdentityResult? identity, ServerIdentityState state, bool requireNla)
    {
        var signIn = _signIns[session.SessionId];
        _lastAttempts[session.SessionId] = (signIn.UserName, signIn.Domain);
        var area = SessionAreaPixels?.Invoke() ?? default;
        using var prepared = new PreparedConnection
        {
            Server = entry.Host,
            ConnectAddress = address,
            Port = entry.Port,
            UserName = signIn.UserName,
            Domain = signIn.Domain,
            TrustServerIdentity = state != ServerIdentityState.NotChecked,
            RequireNla = requireNla,
            DesktopWidth = area.Width,
            DesktopHeight = area.Height,
            Settings = settings,
        };
        prepared.SetSecret(signIn.Secret.Reveal());
        var security = new SessionSecurity
        {
            Identity = state,
            Thumbprint = identity?.Thumbprint,
            CertificateText = SessionSecurity.Describe(identity?.Certificate, state),
            NlaEnforced = prepared.RequireNla,
            Gateway = string.IsNullOrWhiteSpace(settings.GatewayHost) ? null : settings.GatewayHost,
            Shared = SessionSecurity.SharedBy(settings),
        };
        session.UserText = string.IsNullOrEmpty(signIn.Domain) ? signIn.UserName : $@"{signIn.Domain}\{signIn.UserName}";
        LaunchEngine(session, prepared, security);
    }

    private void LaunchEngine(SessionViewModel session, PreparedConnection prepared, SessionSecurity security)
    {
        if (session.IsReconnecting)
        {
            session.Resume(prepared, security);
            return;
        }

        try
        {
            session.Start(_services.CreateHost(), prepared, security);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or DllNotFoundException or FileNotFoundException)
        {
            Log.Error(ex, "Could not start the RDP engine for {Address}", session.Entry.DisplayAddress);
            session.MarkFailed($"Remote Desktop engine: {ex.Message}");
        }

        RefreshLiveMarkers();
    }

    private bool IsPreparing(SessionViewModel session) => Sessions.Contains(session) && session.State == SessionState.Preparing;

    private async Task<string?> FindAddressAsync(string host)
    {
        var lastKnown = _settings.Current.LastKnownAddresses.GetValueOrDefault(HostKey(host));
        var found = await _services.ResolveHost(host, lastKnown);
        if (found.IsLastKnown)
        {
            Log.Warning("{Host} could not be looked up; using the address of the last session, {Address}", host, found.Address);
        }

        return found.Address;
    }

    /// <returns>How the identity was established, or null when the connection must not be made (the session then shows why).</returns>
    private async Task<ServerIdentityState?> DecideIdentityAsync(
        SessionViewModel session, ConnectionEntry entry, ConnectionSettings settings, ServerIdentityResult identity, bool nameFound)
    {
        if (identity.Certificate is null)
        {
            // Never left to the engine: it would refuse such a computer with a Windows dialog of its own.
            Log.Information("Not connecting to {Host}: {Reason}", entry.Host, identity.NotChecked);
            session.MarkFailed(identity.Answered
                ? $"No certificate check: {identity.NotChecked}"
                : nameFound
                    ? $"Unreachable: {entry.Host}, port {entry.Port}"
                    : $"Host not found: {entry.Host}");
            return null;
        }

        if (identity.IsVerified)
        {
            return ServerIdentityState.Verified;
        }

        // "Require a verified server" wins over a remembered decision.
        if (settings.ServerAuthentication == ServerAuthenticationMode.Require)
        {
            session.MarkFailed($"Certificate refused: {string.Join(", ", identity.Problems)}");
            return null;
        }

        if (IsPinned(entry.Host, identity.Thumbprint))
        {
            return ServerIdentityState.Remembered;
        }

        session.MarkPreparing("Waiting for confirmation...");
        var changed = _settings.Current.PinnedServerIdentities.Any(p => p.StartsWith(HostKey(entry.Host) + "#", StringComparison.OrdinalIgnoreCase));
        var dialog = new ServerIdentityViewModel(entry.Name, entry.DisplayAddress, identity, changed);
        if (!await _dialogs.ConfirmServerIdentityAsync(dialog))
        {
            if (Sessions.Contains(session))
            {
                session.MarkFailed("Certificate not accepted");
            }

            return null;
        }

        if (!dialog.RememberChoice || identity.Thumbprint is null)
        {
            return ServerIdentityState.AcceptedOnce;
        }

        PinServerIdentity(entry.Host, identity.Thumbprint);
        return ServerIdentityState.Remembered;
    }

    /// <summary>The server rejected the credentials: ask again in our own prompt (never Windows' dialog) and retry.</summary>
    internal async Task RetryAfterSignInFailedAsync(SessionViewModel session, string reason)
    {
        if (!Sessions.Contains(session) || session.State != SessionState.Failed)
        {
            return;
        }

        if (session.Security is { IsThroughCyberArk: true })
        {
            // There is no password to ask for: CyberArk refused its own ticket or token.
            session.MarkFailed($"Refused by CyberArk: {reason}");
            return;
        }

        var entry = Library.FindConnection(session.Entry.Id) ?? session.Entry;
        var known = _lastAttempts.TryGetValue(session.SessionId, out var previous);
        var credentials = await ResolveCredentialsAsync(entry, reason, known ? previous.UserName : null, known ? previous.Domain : null);
        if (credentials is null || !Sessions.Contains(session))
        {
            return;
        }

        await StartSessionAsync(session, entry, credentials.Value.UserName, credentials.Value.Domain, credentials.Value.Password);
    }

    private static string HostKey(string host) => host.Trim().ToLowerInvariant();

    private bool IsPinned(string host, string? thumbprint) =>
        thumbprint is not null && _settings.Current.PinnedServerIdentities.Contains($"{HostKey(host)}#{thumbprint}", StringComparer.OrdinalIgnoreCase);

    private void PinServerIdentity(string host, string thumbprint) => SaveSettings(s => s with
    {
        PinnedServerIdentities =
        [
            .. s.PinnedServerIdentities.Where(p => !p.StartsWith(HostKey(host) + "#", StringComparison.OrdinalIgnoreCase)),
            $"{HostKey(host)}#{thumbprint.ToLowerInvariant()}",
        ],
    });

    internal DateTimeOffset? LastConnected(ConnectionEntry entry) =>
        _settings.Current.LastConnected.TryGetValue(entry.Id, out var time) ? time : null;

    private void RememberConnected(SessionViewModel session)
    {
        if (Library.FindConnection(session.Entry.Id) is not null)
        {
            SaveSettings(s => s with
            {
                LastConnected = new Dictionary<Guid, DateTimeOffset>(s.LastConnected.Where(l => Library.FindConnection(l.Key) is not null))
                {
                    [session.Entry.Id] = DateTimeOffset.Now,
                },
            });
        }
    }

    /// <summary>Not behind a gateway: only then says the local network anything about the computer.</summary>
    internal bool IsReachedDirectly(ConnectionEntry entry) =>
        !UsesCyberArk(entry) && string.IsNullOrWhiteSpace(Library.ResolveSettings(entry, AppDefaults).GatewayHost);

    /// <summary>How long the computer takes to accept a connection; null when it doesn't.</summary>
    internal async Task<TimeSpan?> MeasurePortAsync(ConnectionEntry entry) =>
        await _services.MeasurePort(await FindAddressAsync(entry.Host) ?? entry.Host, entry.Port, PortTimeout);

    /// <summary>The session signed in: this address is good, keep it in case the next lookup is missed.</summary>
    private void RememberAddress(SessionViewModel session)
    {
        var key = HostKey(session.Entry.Host);
        if (session.ConnectAddress is { } address && _settings.Current.LastKnownAddresses.GetValueOrDefault(key) != address)
        {
            SaveSettings(s => s with { LastKnownAddresses = new Dictionary<string, string>(s.LastKnownAddresses) { [key] = address } });
        }
    }

    private void SaveSettings(Func<AppSettings, AppSettings> change)
    {
        try
        {
            _settings.UpdateDeferred(change);
        }
        catch (InvalidOperationException ex)
        {
            Log.Warning(ex, "Settings are read-only, the change was not saved");
        }
    }
}
