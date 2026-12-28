using CommunityToolkit.Mvvm.Input;
using RDPManager.Core.Connections;
using RDPManager.Core.Providers;
using RDPManager.Core.Sessions;
using RDPManager.Desktop.Services;
using RDPManager.Integrations.CyberArk;
using RDPManager.Rdp;
using Serilog;

namespace RDPManager.Desktop.ViewModels;

/// <summary>
/// CyberArk as the way in (docs/CYBERARK.md): signing in, and sessions through the company's own PSM servers. No password
/// passes through the app; every token stays in memory.
/// </summary>
public sealed partial class MainViewModel
{
    private static readonly TimeSpan PsmIdentityTimeout = TimeSpan.FromSeconds(5); // the ticket is valid for seconds
    private const int MaxPsmAttempts = 3;
    private const string SignInStatus = "Sign in";

    private ICyberArkClient? _cyberArk;
    private IReadOnlyList<CyberArkAccount> _cyberArkAccountList = [];
    private readonly Dictionary<Guid, CyberArkAccount> _cyberArkAccounts = [];

    /// <summary>The reason typed for a session, used again when it reconnects (CyberArk asks each time).</summary>
    private readonly Dictionary<Guid, string> _cyberArkReasons = [];

    private Task<bool>? _cyberArkSigningIn;
    private string? _cyberArkStatus = SignInStatus; // null: loaded
    private bool _isCyberArkBusy;

    /// <summary>What IT set for everyone (registry policy); empty values come from the user's settings.</summary>
    internal CyberArkPolicy CyberArkPolicy { get; init; } = CyberArkPolicy.None;

    public CyberArkNodeViewModel? CyberArkNode { get; private set; }

    /// <summary>The switch in the settings: without it the app has no trace of CyberArk.</summary>
    public bool IsCyberArkEnabled => _settings.Current.CyberArk.Enabled ?? CyberArkTenantText is not null;

    public bool IsCyberArkConfigured => IsCyberArkEnabled && CyberArkTenantText is not null;

    public bool IsCyberArkBusy => _isCyberArkBusy;

    public string CyberArkUserText => _cyberArk is { IsSignedIn: true } client ? client.SignedInUser ?? string.Empty : string.Empty;

    public string CyberArkStatusText => IsCyberArkSignedIn && !IsCyberArkBusy && _cyberArkStatus is null ? CyberArkUserText
        : _cyberArkStatus is null or SignInStatus ? "Not signed in" : _cyberArkStatus;

    public string CyberArkToolTip => this switch
    {
        { IsCyberArkBusy: true } => $"CyberArk: {_cyberArkStatus?.ToLowerInvariant()}",
        { IsCyberArkSignedIn: true } => $"CyberArk: {CyberArkUserText}",
        _ => "CyberArk: not signed in",
    };

    public bool IsCyberArkSignedIn => _cyberArk?.IsSignedIn == true;

    public bool IsCyberArkReady => IsCyberArkSignedIn && !IsCyberArkBusy;

    /// <summary>In an empty library: an account can still be needed.</summary>
    public bool OffersCyberArkSignIn => IsCyberArkEnabled && !IsCyberArkSignedIn;

    /// <summary>"No connections yet" is for people without a library and without CyberArk.</summary>
    public bool ShowEmptyLibrary => IsLibraryEmpty && CyberArkNode is null && !IsSearching;

    private string? CyberArkTenantText =>
        CyberArkPolicy.Tenant ?? (string.IsNullOrWhiteSpace(_settings.Current.CyberArk.Tenant) ? null : _settings.Current.CyberArk.Tenant);

    private CyberArkRoute CyberArkRoute => CyberArkPolicy.Route ?? _settings.Current.CyberArk.Route;

    private string CyberArkComponent =>
        CyberArkPolicy.ConnectionComponent ?? _settings.Current.CyberArk.ConnectionComponent;

    [RelayCommand]
    private async Task SignInToCyberArkAsync()
    {
        if (await EnsureCyberArkSignInAsync(notice: null))
        {
            await AskAboutServersAsync();
        }
    }

    [RelayCommand]
    private async Task SignOutOfCyberArkAsync()
    {
        if (_cyberArk is { } client)
        {
            _cyberArk = null;
            client.SignedOut -= OnCyberArkSignedOut;
            await client.SignOutAsync();
            client.Dispose();
            Log.Information("CyberArk: signed out");
        }

        // Signed out on purpose: the list of privileged accounts goes too.
        _cyberArkAccountList = [];
        _cyberArkStatus = SignInStatus;
        RebuildLibrary();
        RaiseCyberArkState();
    }

    /// <summary>The settings were saved: switched off, the sign-in ends and the accounts go (open sessions stay).</summary>
    private async Task ApplyCyberArkSettingAsync()
    {
        RaiseCyberArkState();
        if (!IsCyberArkEnabled && (_cyberArk is not null || _cyberArkAccountList.Count > 0))
        {
            await SignOutOfCyberArkAsync();
        }
    }

    private void RaiseCyberArkState()
    {
        OnPropertyChanged(nameof(IsCyberArkEnabled));
        OnPropertyChanged(nameof(IsCyberArkConfigured));
        OnPropertyChanged(nameof(IsCyberArkSignedIn));
        OnPropertyChanged(nameof(IsCyberArkBusy));
        OnPropertyChanged(nameof(IsCyberArkReady));
        OnPropertyChanged(nameof(OffersCyberArkSignIn));
        OnPropertyChanged(nameof(CyberArkUserText));
        OnPropertyChanged(nameof(CanUseCyberArkForServers));
        OnPropertyChanged(nameof(ServersUseCyberArk));
        OnPropertyChanged(nameof(ServersAccounts));
        OnPropertyChanged(nameof(CyberArkStatusText));
        OnPropertyChanged(nameof(CyberArkToolTip));
        OnPropertyChanged(nameof(ShowEmptyLibrary));
    }

    [RelayCommand]
    private async Task RefreshCyberArkAsync()
    {
        if (!IsCyberArkSignedIn)
        {
            await SignInToCyberArkAsync();
            return;
        }

        if (await LoadCyberArkAccountsAsync() is { } problem)
        {
            await _dialogs.ShowMessageAsync("CyberArk", problem);
        }
    }

    /// <summary>Signs in (one dialog at a time). True when signed in afterwards.</summary>
    private Task<bool> EnsureCyberArkSignInAsync(string? notice)
    {
        if (IsCyberArkSignedIn)
        {
            return Task.FromResult(true);
        }

        if (_cyberArkSigningIn is { IsCompleted: false } running)
        {
            return running;
        }

        return _cyberArkSigningIn = Run();

        async Task<bool> Run()
        {
            var saved = _settings.Current.CyberArk;
            var dialog = new CyberArkSignInViewModel(
                CyberArkTenantText, saved.UserName, tenantSetByPolicy: CyberArkPolicy.Tenant is not null,
                CyberArkPolicy.IdentityUrl ?? saved.IdentityUrl, _services.CreateCyberArk, _dialogs.OpenLink, notice);
            SetCyberArkStatus("Signing in...", busy: true);
            if (!await _dialogs.SignInToCyberArkAsync(dialog) || dialog.Client is not { } client)
            {
                SetCyberArkStatus(SignInStatus);
                return false;
            }

            _cyberArk?.Dispose();
            _cyberArk = client;
            client.SignedOut += OnCyberArkSignedOut;
            SaveSettings(s => s with
            {
                CyberArk = s.CyberArk with
                {
                    Tenant = CyberArkPolicy.Tenant is null ? dialog.Tenant.Trim() : s.CyberArk.Tenant,
                    UserName = dialog.UserName.Trim(),
                },
            });
            await LoadCyberArkAccountsAsync();
            return true;
        }
    }

    /// <returns>Null when loaded, otherwise what went wrong (for the user).</returns>
    private async Task<string?> LoadCyberArkAccountsAsync()
    {
        if (_cyberArk is not { IsSignedIn: true } client)
        {
            return "Not signed in";
        }

        SetCyberArkStatus("Loading...", busy: true);
        try
        {
            _cyberArkAccountList = await client.GetAccountsAsync(CancellationToken.None);
            Log.Information("CyberArk: {Count} accounts available", _cyberArkAccountList.Count);
            SetCyberArkStatus(null);
            RebuildLibrary();
            return null;
        }
        catch (CyberArkException ex)
        {
            Log.Warning("CyberArk: accounts not loaded: {Problem} {Code} {Correlation}", ex.Problem, ex.ErrorCode, ex.CorrelationId);
            SetCyberArkStatus(IsCyberArkSignedIn ? "Not loaded" : SignInStatus);
            return ex.Message;
        }
    }

    private void OnCyberArkSignedOut(object? sender, EventArgs e) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        Log.Information("CyberArk: the sign-in ended");
        SetCyberArkStatus(SignInStatus); // the accounts stay listed; connecting one signs in again
    });

    private void SetCyberArkStatus(string? status, bool busy = false)
    {
        (_cyberArkStatus, _isCyberArkBusy) = (status, busy);
        RaiseCyberArkState();
        if (CyberArkNode is { } node)
        {
            node.Status = status;
            node.SignedInUser = _cyberArk is { IsSignedIn: true } client ? client.SignedInUser : null;
            node.Refresh();
        }
    }

    /// <summary>Connecting through CyberArk: a tab, then <see cref="StartCyberArkSessionAsync"/>.</summary>
    /// <param name="entry">The connection.</param>
    /// <param name="reuse">The tab to connect in, or null for a new one.</param>
    /// <param name="file">A connection file downloaded from CyberArk's portal, when that was opened.</param>
    private async Task ConnectCyberArkAsync(ConnectionEntry entry, SessionViewModel? reuse, InfrastructureAccessConnection? file = null)
    {
        var failedBefore = reuse is { IsFailed: true };
        var session = reuse ?? new SessionViewModel(this, entry);
        session.Entry = entry;
        session.MarkPreparing("Connecting via CyberArk...");
        if (reuse is null)
        {
            Sessions.Add(session);
        }

        if (file is not null)
        {
            _cyberArkFiles[session.SessionId] = file;
        }
        else if (failedBefore)
        {
            _cyberArkFiles.Remove(session.SessionId); // its token is no good any more: the user signs in instead
        }

        Show(session);
        await StartCyberArkSessionAsync(session, interactive: true, () => IsPreparing(session));
    }

    /// <summary>Starts the session on the way the company uses. <paramref name="interactive"/>: may ask; restoring a lost session never does.</summary>
    private Task<CyberArkStart> StartCyberArkSessionAsync(SessionViewModel session, bool interactive, Func<bool> stillWanted) =>
        CyberArkRoute == CyberArkRoute.SessionManager && session.Entry.Credential.Source == CredentialSource.ProviderManaged
            ? StartPsmSessionAsync(session, interactive, stillWanted)
            : StartInfrastructureAccessAsync(session, interactive, stillWanted);

    private enum CyberArkStart
    {
        Started,
        Failed,

        /// <summary>CyberArk or its server didn't answer (restoring waits and tries again).</summary>
        Unreachable,
    }

    /// <summary>
    /// Asks CyberArk for a PSM connection (a one-time ticket, valid for seconds), checks the PSM server and connects at
    /// once. <paramref name="interactive"/>: may ask (sign-in, reason, an unknown server); restoring a lost session never asks.
    /// </summary>
    private async Task<CyberArkStart> StartPsmSessionAsync(SessionViewModel session, bool interactive, Func<bool> stillWanted)
    {
        var entry = session.Entry;
        if (!_cyberArkAccounts.TryGetValue(entry.Id, out var account))
        {
            session.MarkFailed("Account no longer available");
            return CyberArkStart.Failed;
        }

        var settings = Library.ResolveSettings(entry, AppDefaults) with { GatewayHost = null }; // PSM is the way in
        var reason = _cyberArkReasons.GetValueOrDefault(session.SessionId);
        string? acceptedThumbprint = null;
        for (var attempt = 1; attempt <= MaxPsmAttempts; attempt++)
        {
            if (!IsCyberArkSignedIn)
            {
                if (!interactive || !await EnsureCyberArkSignInAsync($"Connection: {entry.Name}"))
                {
                    Fail("Not signed in to CyberArk");
                    return CyberArkStart.Failed;
                }

                if (!stillWanted())
                {
                    return CyberArkStart.Failed;
                }
            }

            Progress("Requesting access...");
            PsmConnection psm;
            try
            {
                psm = await _cyberArk!.ConnectAsync(account.Id, CyberArkComponent, reason, CancellationToken.None);
            }
            catch (CyberArkException ex) when (ex.Problem == CyberArkProblem.ReasonRequired && interactive && reason is null)
            {
                reason = await _dialogs.AskTextAsync(
                    $"Connect to {entry.Name}",
                    "Reason required by CyberArk",
                    "Ticket number or reason");
                if (string.IsNullOrWhiteSpace(reason))
                {
                    Fail("Reason required by CyberArk");
                    return CyberArkStart.Failed;
                }

                _cyberArkReasons[session.SessionId] = reason;
                continue;
            }
            catch (CyberArkException ex) when (ex.Problem == CyberArkProblem.SignInRequired && interactive)
            {
                continue; // signs in again at the top
            }
            catch (CyberArkException ex)
            {
                Log.Warning("CyberArk: no PSM connection for account {Account}: {Problem} {Code} {Correlation}", account.Id, ex.Problem, ex.ErrorCode, ex.CorrelationId);
                if (ex.Problem == CyberArkProblem.Unreachable && !interactive)
                {
                    return CyberArkStart.Unreachable; // restoring: wait and try again
                }

                Fail(ex.ErrorCode is null ? ex.Message : $"{ex.Message} ({ex.ErrorCode})");
                return CyberArkStart.Failed;
            }

            if (!stillWanted())
            {
                return CyberArkStart.Failed;
            }

            // The ticket waits for nobody: an unknown server is asked about, and the connection then starts with a fresh one.
            Progress("Checking certificate...");
            var address = await FindAddressAsync(psm.Server);
            var identity = await _services.CheckIdentity(address ?? psm.Server, psm.Port, psm.Server, PsmIdentityTimeout);
            if (!stillWanted())
            {
                return CyberArkStart.Failed;
            }

            var psmEntry = entry with { Name = $"CyberArk PSM {psm.Server}", Host = psm.Server, Port = psm.Port };
            ServerIdentityState state;
            if (identity.Certificate is null)
            {
                if (!interactive)
                {
                    return CyberArkStart.Unreachable;
                }

                Fail($"Unreachable: PSM {psm.Server}, port {psm.Port}");
                return CyberArkStart.Unreachable;
            }
            else if (identity.IsVerified)
            {
                state = ServerIdentityState.Verified;
            }
            else if (IsPinned(psm.Server, identity.Thumbprint))
            {
                state = ServerIdentityState.Remembered;
            }
            else if (acceptedThumbprint is not null && string.Equals(acceptedThumbprint, identity.Thumbprint, StringComparison.OrdinalIgnoreCase))
            {
                state = ServerIdentityState.AcceptedOnce;
            }
            else if (settings.ServerAuthentication == ServerAuthenticationMode.Require || !interactive)
            {
                Fail($"PSM certificate refused: {string.Join(", ", identity.Problems)}");
                return CyberArkStart.Failed;
            }
            else
            {
                if (await DecideIdentityAsync(session, psmEntry, settings, identity, nameFound: true) is not { } decided)
                {
                    return CyberArkStart.Failed;
                }

                acceptedThumbprint = decided == ServerIdentityState.AcceptedOnce ? identity.Thumbprint : null;
                if (!stillWanted())
                {
                    return CyberArkStart.Failed;
                }

                continue; // the ticket has run out meanwhile: a fresh one
            }

            Progress("Connecting via CyberArk...");
            StartTicketEngine(session, settings, psm, address, identity, state);
            return CyberArkStart.Started;
        }

        Fail("No connection from CyberArk");
        return CyberArkStart.Failed;

        void Progress(string text)
        {
            if (interactive && stillWanted())
            {
                session.MarkPreparing(text);
            }
        }

        void Fail(string message)
        {
            if (Sessions.Contains(session) && session.State != SessionState.Closed)
            {
                session.MarkFailed(message);
            }
        }
    }

    private void StartTicketEngine(
        SessionViewModel session, ConnectionSettings settings, PsmConnection psm, string? address, ServerIdentityResult identity, ServerIdentityState state)
    {
        var area = SessionAreaPixels?.Invoke() ?? default;
        using var prepared = new PreparedConnection
        {
            Server = psm.Server,
            ConnectAddress = address,
            Port = psm.Port,
            UserName = psm.UserName,
            StartProgram = psm.StartProgram,
            SignInByTicket = true,
            TrustServerIdentity = true,
            DesktopWidth = area.Width,
            DesktopHeight = area.Height,
            Settings = settings,
        };
        var security = new SessionSecurity
        {
            Identity = state,
            Thumbprint = identity.Thumbprint,
            CertificateText = SessionSecurity.Describe(identity.Certificate, state),
            ThroughCyberArk = psm.Server,
            CyberArkRoute = CyberArkRoute.SessionManager,
            Shared = SessionSecurity.SharedBy(settings),
        };
        session.UserText = session.Entry.UserName;
        LaunchEngine(session, prepared, security);
    }

    /// <summary>The app closes: end the sign-in at CyberArk (best effort; the token dies with the process anyway).</summary>
    private void EndCyberArkSignIn()
    {
        if (_cyberArk is { } client)
        {
            _cyberArk = null;
            _ = client.SignOutAsync().ContinueWith(_ => client.Dispose(), TaskScheduler.Default);
        }
    }
}
