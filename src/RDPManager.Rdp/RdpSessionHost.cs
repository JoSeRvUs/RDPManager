using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Devolutions.MsRdpEx.Avalonia;
using MSTSCLib;
using RDPManager.Core.Connections;
using RDPManager.Core.Providers;
using RDPManager.Core.Sessions;
using BinaryString = MsRdpEx.Interop.BinaryString;

namespace RDPManager.Rdp;

/// <summary>
/// <see cref="ISessionHost"/> on Devolutions MsRdpEx. UI thread only. Every prompt of the engine is off: the app verifies the
/// server first (<see cref="ServerCertificateProbe"/>), binds that to the connection with NLA, and gets failures as
/// disconnect codes.
/// </summary>
public sealed class RdpSessionHost : IRdpSessionHost
{
    private const int MinRemoteSize = 200;  // the engine's minimum; a smaller view is hidden or still being laid out
    private const int MaxRemoteSize = 8192;
    private const int ResizeAttempts = 4;   // the display channel opens shortly after sign-in
    private static readonly TimeSpan ResizeDelay = TimeSpan.FromMilliseconds(200);

    private static readonly TimeSpan IdleTime = TimeSpan.FromSeconds(2);

    private const uint AuthenticationLevelNoWarning = 0; // identity already verified (or accepted) by the app
    private const uint AuthenticationLevelRequire = 1;   // not verified: the engine refuses instead of asking
    private const int KeyboardHookLocal = 0;   // Windows shortcuts stay on this PC
    private const int KeyboardHookRemote = 1;  // Windows shortcuts go to the session
    private const int AudioPlayOnClient = 0;
    private const int AudioDoNotPlay = 2;

    private static readonly TimeSpan WarningPoll = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan WarningTimeout = TimeSpan.FromSeconds(3);

    private static int _unexpectedDialogs;

    private readonly RdpClientView _view;
    private RdpClientEventSubscription? _events;
    private PendingConnect? _pending;
    private bool _disconnectRequested;
    private bool _identityNotVerified;
    private bool _disposed;
    private readonly DispatcherTimer _resizeTimer = new() { Interval = ResizeDelay };
    private (PixelSize Size, uint Scale) _requestedDisplay;
    private int _resizeFailures;

    public RdpSessionHost()
    {
        _view = new RdpClientView { UseRemoteKeyboardShortcuts = true, DisplayMode = RdpDisplayMode.FitToWindow };
        _view.ClientReady += OnClientReady;
        _view.LoginCompleted += (_, _) =>
        {
            LoginCompleted?.Invoke(this, EventArgs.Empty);
            ScheduleResize();
        };
        _view.StatusChanged += (_, e) => StatusChanged?.Invoke(this, e.Message);
        _view.RemoteDesktopSizeChanged += (_, e) =>
        {
            Diagnostic?.Invoke(this, $"remote desktop size {e.Width}x{e.Height}");
            RemoteSizeChanged?.Invoke(this, new PixelSize(e.Width, e.Height));
        };

        // The event comes before the new size can be read, and in bursts while dragging: one timer handles both.
        _view.ViewportPixelSizeChanged += (_, _) => ScheduleResize();
        _view.SizeChanged += (_, _) => ScheduleResize();
        _resizeTimer.Tick += (_, _) => ApplyViewportSize();
    }

    public event EventHandler? Connected;

    public event EventHandler? LoginCompleted;


    public event EventHandler<SessionDisconnectedEventArgs>? Disconnected;

    public event EventHandler<NetworkQuality>? NetworkChanged;

    public event EventHandler<string>? StatusChanged;

    public event EventHandler? FullScreenRequested;

    public event EventHandler? LeaveFullScreenRequested;

    public event EventHandler<PixelSize>? RemoteSizeChanged;

    public event EventHandler? MinimizeRequested;

    public event EventHandler? EngineReady;

    public event EventHandler<string>? Diagnostic;

    /// <summary>How often the engine showed a dialog of its own (should stay 0; diagnostics and tests).</summary>
    public static int UnexpectedDialogCount => _unexpectedDialogs;

    public Control View => _view;

    public nint WindowHandle => _disposed ? 0 : _view.HostWindowHandle;

    public void Focus()
    {
        if (!_disposed && _view.IsConnectionActive)
        {
            _view.FocusSession();
        }
    }

    /// <summary>
    /// Scan codes through the engine's documented SendKeys. Del is the numeric-keypad key (0x53 without the extended flag),
    /// which Windows treats the same.
    /// </summary>
    public bool SendCtrlAltDel()
    {
        if (_disposed || !_view.IsConnectionActive)
        {
            return false;
        }

        const int ctrl = 0x1D, alt = 0x38, del = 0x53;
        int[] keys = [ctrl, alt, del, del, alt, ctrl];
        MsRdpEx.Interop.VariantBool[] keyUp = [false, false, false, true, true, true];
        try
        {
            _view.FocusSession(); // the engine only sends keys while it has the keyboard

            // All six keys in one call, as the engine expects: the wrapper only takes one key a call, so this goes to the
            // generated interface under it.
            if (ProxyObject.Unpack(_view.GetClient<IMsRdpClientNonScriptable>()) is not MsRdpEx.Interop.IMsRdpClientNonScriptable client)
            {
                Diagnostic?.Invoke(this, "Ctrl+Alt+Del could not be sent: the engine has no SendKeys");
                return false;
            }

            unsafe
            {
                fixed (MsRdpEx.Interop.VariantBool* up = keyUp)
                fixed (int* data = keys)
                {
                    client.SendKeys(keys.Length, up, data);
                }
            }

            Diagnostic?.Invoke(this, "sent Ctrl+Alt+Del");
            return true;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException or InvalidOperationException or ArgumentException)
        {
            Diagnostic?.Invoke(this, $"Ctrl+Alt+Del could not be sent: {ex.Message}");
            return false;
        }
    }

    public void Connect(PreparedConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Copy what we need: the caller disposes (and zeroes) the prepared connection right after this call.
        _pending = new PendingConnect(
            connection.Server,
            connection.ConnectAddress,
            connection.Port,
            connection.UserName ?? string.Empty,
            connection.Domain ?? string.Empty,
            new string(connection.Secret),
            connection.StartProgram,
            connection.GatewayToken,
            connection.Settings,
            connection.TrustServerIdentity,
            connection.RequireNla,
            connection.SignInByTicket,
            connection.DesktopWidth,
            connection.DesktopHeight);
        _disconnectRequested = false;

        if (_view.IsClientReady)
        {
            _ = ConnectWhenIdleAsync();
        }
        else
        {
            StatusChanged?.Invoke(this, "Starting...");
        }
    }

    public void Disconnect()
    {
        if (_disposed)
        {
            return;
        }

        _disconnectRequested = true;
        _pending = null;
        if (_view.IsConnectionActive)
        {
            _view.Disconnect();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _resizeTimer.Stop();
        _pending = null;
        if (_events is null)
        {
            _view.Dispose(); // the engine never started
            return;
        }

        _events.Dispose();
        _events = null;
        _ = CloseWhenIdleAsync();
    }

    /// <summary>
    /// The engine reports a disconnect before its threads are done; destroying it in that moment can freeze the app for good.
    /// So only the view leaves the screen at once, and the engine is destroyed when it is idle.
    /// </summary>
    private async Task CloseWhenIdleAsync()
    {
        do
        {
            await Task.Delay(IdleTime);
        }
        while (IsEngineConnected());

        _view.Dispose();
        Diagnostic?.Invoke(this, "engine closed");
    }
    /// <summary>After a lost session the same engine connects again, as soon as it is done with the old connection.</summary>
    private async Task ConnectWhenIdleAsync()
    {
        while (!_disposed && IsEngineConnected())
        {
            await Task.Delay(100);
        }

        StartPendingConnect();
    }

    private bool IsEngineConnected()
    {
        try
        {
            return _view.GetClient<IMsRdpClient>().Connected != 0;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or InvalidCastException or ObjectDisposedException)
        {
            return false; // the engine is gone already
        }
    }

    private void OnClientReady(object? sender, EventArgs e)
    {
        if (_events is null)
        {
            _events = RdpClientEvents.Subscribe(_view.GetClient<IMsRdpClient>());
            _events.Connected += () => Connected?.Invoke(this, EventArgs.Empty);

            // DisconnectedWithDetails does not fire for the embedded control, so the details are read from the control
            // instead.
            _events.Disconnected += OnEngineDisconnected;
            _events.Warning += code => Diagnostic?.Invoke(this, $"engine warning {code}");
            _events.FatalError += code => Diagnostic?.Invoke(this, $"engine fatal error {code}");
            _events.LogonError += code => Diagnostic?.Invoke(this, $"engine logon error {code}");
            _events.NetworkStatusChanged += (quality, bandwidth, roundTrip) => NetworkChanged?.Invoke(this, new NetworkQuality((int)quality, bandwidth, roundTrip));

            // Documented container hooks: the app owns full screen and minimizing.
            _events.FullScreenRequested += () => FullScreenRequested?.Invoke(this, EventArgs.Empty);
            _events.LeaveFullScreenRequested += () => LeaveFullScreenRequested?.Invoke(this, EventArgs.Empty);
            _events.ContainerMinimizeRequested += () => MinimizeRequested?.Invoke(this, EventArgs.Empty);

            // Every prompt is switched off; if the engine ever shows one anyway, record it (never touch it).
            _events.DialogDisplaying += () =>
            {
                Interlocked.Increment(ref _unexpectedDialogs);
                Diagnostic?.Invoke(this, "WARNING: the engine displayed a dialog of its own");
            };
            _events.AuthenticationWarningDisplayed += OnIdentityNotVerified;
        }

        EngineReady?.Invoke(this, EventArgs.Empty);
        if (_pending is not null)
        {
            StartPendingConnect();
        }
    }

    /// <summary>
    /// Behind a gateway only the engine sees the computer's certificate. When it can't verify it, it waits until a Windows
    /// dialog with nothing to decide is closed. So that is closed at once, and the app says what happened.
    /// </summary>
    private async void OnIdentityNotVerified()
    {
        _identityNotVerified = true;
        Diagnostic?.Invoke(this, "the engine could not verify the computer behind the gateway");
        var before = WarningDialog.Open();
        for (var waited = TimeSpan.Zero; waited < WarningTimeout && !_disposed; waited += WarningPoll)
        {
            await Task.Delay(WarningPoll);
            if (WarningDialog.Open().Except(before).ToList() is { Count: > 0 } shown)
            {
                shown.ForEach(WarningDialog.Dismiss);
                return;
            }
        }
    }

    private void ScheduleResize()
    {
        if (!_disposed)
        {
            _resizeTimer.Stop();
            _resizeTimer.Start();
        }
    }

    /// <summary>The remote resolution and scaling follow the view (RDP display control channel).</summary>
    private void ApplyViewportSize()
    {
        _resizeTimer.Stop();
        if (_disposed || !_view.IsLoginCompleted || !_view.IsConnectionActive)
        {
            return;
        }

        var view = _view.ViewportPixelSize;
        if (view.Width < MinRemoteSize || view.Height < MinRemoteSize)
        {
            return; // hidden tab or not laid out yet
        }

        var size = new PixelSize(Math.Min(view.Width, MaxRemoteSize) & ~1, Math.Min(view.Height, MaxRemoteSize)); // the protocol wants an even width
        var scale = ScalePercent();
        if (_requestedDisplay == (size, scale))
        {
            return;
        }

        var width = (uint)size.Width;
        var height = (uint)size.Height;
        if (_view.TryUpdateSessionDisplaySettings(width, height, width, height, 0, scale, 100))
        {
            _requestedDisplay = (size, scale);
            _resizeFailures = 0;
        }
        else if (++_resizeFailures < ResizeAttempts)
        {
            ScheduleResize();
        }
        else if (_resizeFailures == ResizeAttempts)
        {
            // Older servers can't change the resolution of a running session: scale the picture instead of scrolling it.
            Diagnostic?.Invoke(this, "the server can't change its resolution, scaling the picture instead");
            _view.GetClient<IMsRdpClient10>().AdvancedSettings9.SmartSizing = true;
        }
    }

    private uint ScalePercent() =>
        (uint)Math.Clamp((int)Math.Round((TopLevel.GetTopLevel(_view)?.RenderScaling ?? 1) * 100), 100, 500);

    private void OnEngineDisconnected(int reason)
    {
        int? extended = null;
        string? windowsText = null;
        try
        {
            var client = _view.GetClient<IMsRdpClient10>();
            extended = (int)client.ExtendedDisconnectReason;
            var description = client.GetErrorDescription((uint)reason, (uint)extended.Value).ToString();
            windowsText = description.ReplaceLineEndings(" ").Trim();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or InvalidCastException or ObjectDisposedException)
        {
            Diagnostic?.Invoke(this, $"could not read disconnect details: {ex.Message}");
        }

        Diagnostic?.Invoke(this, $"engine disconnected: reason {reason}, extended {extended}: {windowsText}");
        Disconnected?.Invoke(this, _identityNotVerified && !_disconnectRequested
            ? new SessionDisconnectedEventArgs(reason, extended, "Certificate not verifiable", initiatedLocally: false, DisconnectCategory.NotVerified)
            : new SessionDisconnectedEventArgs(reason, extended, DisconnectClassifier.Describe(reason, extended), _disconnectRequested));
    }

    private void StartPendingConnect()
    {
        var pending = _pending;
        _pending = null;
        if (pending is null)
        {
            return;
        }

        try
        {
            _identityNotVerified = false;
            var authenticationLevel = Configure(pending);
            var address = pending.ConnectAddress ?? pending.Server;
            _requestedDisplay = (new PixelSize(pending.DesktopWidth, pending.DesktopHeight), 100);
            _resizeFailures = 0;
            _view.Connect(new RdpConnectionSettings(
                address,
                pending.UserName,
                pending.Password,
                pending.Domain,
                DesktopWidth: pending.DesktopWidth,
                DesktopHeight: pending.DesktopHeight,
                RdpFileContents: RdpFileFor(address, pending, authenticationLevel),
                RedirectClipboard: pending.Settings.RedirectClipboard ?? true));
            VerifyPolicy(authenticationLevel);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InvalidCastException or System.Runtime.InteropServices.COMException)
        {
            Disconnected?.Invoke(this, new SessionDisconnectedEventArgs(-1, null, $"Remote Desktop engine: {ex.Message}", false));
        }
    }

    /// <summary>
    /// MsRdpEx applies its .rdp channel after the properties, so the policy is passed there too and verified afterwards.
    /// </summary>
    private static string RdpFileFor(string address, PendingConnect pending, uint authenticationLevel)
    {
        var host = address.Contains(':', StringComparison.Ordinal) && !address.StartsWith('[') ? $"[{address}]" : address;
        var lines = new List<string>
        {
            $"full address:s:{host}:{pending.Port}",
            $"server port:i:{pending.Port}",
            $"authentication level:i:{authenticationLevel}",
            $"enablecredsspsupport:i:{(pending.SignInByTicket ? 0 : 1)}",
            $"negotiate security layer:i:{(pending.RequireNla ? 0 : 1)}",
            "dynamic resolution:i:1",
            $"keyboardhook:i:{(pending.Settings.WindowsKeysInSession ?? true ? KeyboardHookRemote : KeyboardHookLocal)}",
        };
        if (pending.DesktopWidth > 0 && pending.DesktopHeight > 0)
        {
            lines.Add($"desktopwidth:i:{pending.DesktopWidth}");
            lines.Add($"desktopheight:i:{pending.DesktopHeight}");
        }

        return string.Join("\r\n", lines);
    }

    private void VerifyPolicy(uint authenticationLevel)
    {
        try
        {
            var advanced = _view.GetClient<IMsRdpClient10>().AdvancedSettings9;
            var actual = advanced.AuthenticationLevel;
            if (actual != authenticationLevel)
            {
                Diagnostic?.Invoke(this, $"authentication level was {actual}, re-applied {authenticationLevel}");
                advanced.AuthenticationLevel = authenticationLevel;
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            Diagnostic?.Invoke(this, $"authentication level could not be verified: {ex.Message}");
        }
    }

    /// <returns>The certificate policy (AuthenticationLevel) that was applied.</returns>
    private uint Configure(PendingConnect pending)
    {
        var settings = pending.Settings;
        var client = _view.GetClient<IMsRdpClient10>();

        var advanced = client.AdvancedSettings9;
        advanced.RDPPort = pending.Port;

        // The app verified the server before connecting, or the user accepted it. Others are refused by the engine instead of
        // prompted.
        var authenticationLevel = pending.TrustServerIdentity ? AuthenticationLevelNoWarning : AuthenticationLevelRequire;
        advanced.AuthenticationLevel = authenticationLevel;
        advanced.EnableCredSspSupport = !pending.SignInByTicket; // a PSM ticket signs in on the server side, without CredSSP

        // The engine only reports requests (Ctrl+Alt+Break) and never shows its bar.
        advanced.ContainerHandledFullScreen = 1;

        advanced.RedirectDrives = false; // files go through copy and paste only
        advanced.RedirectPrinters = settings.RedirectPrinters ?? false;
        advanced.RedirectSmartCards = settings.RedirectSmartCards ?? false;
        advanced.AudioCaptureRedirectionMode = settings.RedirectMicrophone ?? false;
        advanced.ConnectToAdministerServer = settings.ConnectToConsole ?? false;
        switch (settings.Performance)
        {
            case PerformanceProfile.Lan:
                advanced.PerformanceFlags = 0x80 | 0x100; // font smoothing + desktop composition
                advanced.NetworkConnectionType = 6;       // CONNECTION_TYPE_LAN
                break;
            case PerformanceProfile.Wan:
                advanced.PerformanceFlags = 0x01 | 0x02 | 0x04 | 0x08 | 0x20; // no wallpaper, full-window drag, menu animations, themes, cursor shadow
                advanced.NetworkConnectionType = 5;                          // CONNECTION_TYPE_WAN
                break;
        }

        // The app restores lost sessions itself: the engine's own reconnect draws a box inside the session, doesn't tell the
        // app and gives up after about 30 s.
        advanced.EnableAutoReconnect = false;

        var windowsKeysInSession = settings.WindowsKeysInSession ?? true;
        _view.UseRemoteKeyboardShortcuts = windowsKeysInSession;

        var secured = client.SecuredSettings3;
        secured.KeyboardHookMode = windowsKeysInSession ? KeyboardHookRemote : KeyboardHookLocal;
        secured.AudioRedirectionMode = settings.RedirectAudioPlayback ?? true ? AudioPlayOnClient : AudioDoNotPlay;
        if (!string.IsNullOrEmpty(pending.StartProgram))
        {
            secured.StartProgram = new BinaryString(pending.StartProgram);
        }

        // Failures arrive as disconnect codes, and the app asks in its own dialogs.
        var nonScriptable = _view.GetClient<IMsRdpClientNonScriptable5>();
        nonScriptable.AllowPromptingForCredentials = false;
        nonScriptable.NegotiateSecurityLayer = !pending.RequireNla; // no negotiation = TLS + NLA at once, no way down
        nonScriptable.ShowRedirectionWarningDialog = false;
        nonScriptable.WarnAboutSendingCredentials = false;
        nonScriptable.WarnAboutClipboardRedirection = false;
        nonScriptable.WarnAboutPrinterRedirection = false;
        nonScriptable.WarnAboutDirectXRedirection = false;
        nonScriptable.DisableConnectionBar = true;

        if (!string.IsNullOrWhiteSpace(settings.GatewayHost))
        {
            var port = settings.GatewayPort ?? 443;
            var transport = client.TransportSettings2;
            transport.GatewayHostname = new BinaryString(port == 443 ? settings.GatewayHost : $"{settings.GatewayHost}:{port}");
            transport.GatewayUsageMethod = 1;        // TSC_PROXY_MODE_DIRECT: always use the gateway
            transport.GatewayProfileUsageMethod = 1; // explicit settings
            transport.GatewayCredSharing = 1;        // reuse the session credentials for the gateway
            if (pending.GatewayToken is { } token)
            {
                // What Windows' own client does with an .rdp file's "gatewayaccesstoken": the token goes to the gateway as
                // the "PAA cookie".
                transport.GatewayCredsSource = 5;    // an .rdp file's "gatewaycredentialssource:i:5": a token, never a prompt
                var cookie = client.TransportSettings3;
                var protectedToken = GatewayCookie.Protect(token);
                cookie.GatewayCredSourceCookie = 1;
                cookie.GatewayEncryptedAuthCookie = new BinaryString(protectedToken);
                cookie.GatewayEncryptedAuthCookieSize = (uint)protectedToken.Length;
            }
            else
            {
                transport.GatewayCredsSource = 0;    // user name and password
            }
        }

        return authenticationLevel;
    }

    private sealed record PendingConnect(
        string Server,
        string? ConnectAddress,
        int Port,
        string UserName,
        string Domain,
        string Password,
        string? StartProgram,
        string? GatewayToken,
        ConnectionSettings Settings,
        bool TrustServerIdentity,
        bool RequireNla,
        bool SignInByTicket,
        int DesktopWidth,
        int DesktopHeight);
}
