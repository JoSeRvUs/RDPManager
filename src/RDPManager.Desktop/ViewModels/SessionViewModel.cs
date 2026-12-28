using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using RDPManager.Core.Connections;
using RDPManager.Core.Providers;
using RDPManager.Core.Sessions;
using RDPManager.Rdp;
using Serilog;

namespace RDPManager.Desktop.ViewModels;

/// <summary>One tab. Every connection the user starts gets a fresh engine, so no state leaks between attempts.</summary>
public sealed partial class SessionViewModel : ObservableObject, IDisposable
{
    private IRdpSessionHost? _host;
    private DateTime? _connectedAt;
    internal const string ConnectingText = "Connecting...";
    private const string EndedHereText = "Disconnected by user"; // the engine calls it an internal error

    private bool _engineReady;
    private CancellationTokenSource? _restoring;

    /// <summary>A session that held this long was healthy: the next loss starts counting attempts from 1 again.</summary>
    private static readonly TimeSpan StableAfter = TimeSpan.FromSeconds(30);

    [ObservableProperty]
    private ConnectionEntry _entry;

    [ObservableProperty]
    private SessionState _state = SessionState.Preparing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusDetail))]
    private string _statusText = "Preparing...";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReason))]
    private string? _errorText;

    [ObservableProperty]
    private Control? _hostView;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private SessionSecurity? _security;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemoteSizeText), nameof(DetailText))]
    private PixelSize _remoteSize;

    public string RemoteSizeText => RemoteSize.Width > 0 ? $"{RemoteSize.Width} × {RemoteSize.Height}" : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUser), nameof(DetailText))]
    private string? _userText;

    public bool HasUser => !string.IsNullOrEmpty(UserText);

    /// <summary>The basics in one line, for a title bar with room for them: time, user, computer, resolution.</summary>
    public string DetailText => IsConnected
        ? string.Join("  ·  ", new[] { ConnectedForText, UserText, HasOwnAddress ? Address : null, RemoteSizeText }.Where(t => !string.IsNullOrEmpty(t)))
        : StateText;

    public SessionViewModel(MainViewModel owner, ConnectionEntry entry)
    {
        Owner = owner;
        _entry = entry;
    }

    public MainViewModel Owner { get; }

    public Guid SessionId { get; } = Guid.NewGuid();

    public string Title => Entry.Name;

    /// <summary>The name of the tab for screen readers.</summary>
    public override string ToString() => Title;

    public string Address => Entry.DisplayAddress;

    /// <summary>False for a host typed into the search field: its name is its address.</summary>
    public bool HasOwnAddress => !string.Equals(Address, Title, StringComparison.OrdinalIgnoreCase);

    /// <summary>The status says more than the page's title, which already says "Connecting".</summary>
    public bool HasStatusDetail => StatusText != ConnectingText;

    public bool IsConnecting => State is SessionState.Preparing or SessionState.Connecting or SessionState.Reconnecting;

    public bool IsReconnecting => State == SessionState.Reconnecting;

    public bool IsConnected => State == SessionState.Connected;

    public bool IsFailed => State == SessionState.Failed;

    public bool IsDisconnected => State == SessionState.Disconnected;

    /// <summary>
    /// The engine's window exists while connecting or connected, also for a tab that is not selected: it needs a live window
    /// to start.
    /// </summary>
    public bool IsViewRealized => State is SessionState.Connecting or SessionState.Connected or SessionState.Reconnecting && (IsShown || !_engineReady);

    /// <summary>On screen: in its own window, the selected tab, or every tab when they are side by side.</summary>
    public bool IsShown => IsDetached || IsSelected || Owner.IsGridShown;

    /// <summary>The engine's window; zero while there is none.</summary>
    internal nint EngineWindow => _host?.WindowHandle ?? 0;

    /// <summary>The app's full screen shows this session: it goes to the very edges.</summary>
    public bool IsFillingTheScreen => Owner.IsFullScreen && !IsDetached;

    public bool HasEdge => IsSelected && Owner.IsGridShown && !IsDetached;

    private bool _isDetached;

    public bool IsDetached
    {
        get => _isDetached;
        internal set
        {
            if (SetProperty(ref _isDetached, value))
            {
                OnLayoutChanged();
                OnPropertyChanged(nameof(CloseText));
            }
        }
    }

    internal Avalonia.Size? OwnWindowSize { get; set; }

    public string CloseText => IsDetached ? "Close" : "Close tab";

    internal void OnLayoutChanged() => OnIsSelectedChanged(IsSelected);

    /// <summary>
    /// Full size only once signed in: before that the engine's blank surface would show, so its window is a single point
    /// outside the app's.
    /// </summary>
    public bool IsViewVisible => IsShown && State == SessionState.Connected;

    /// <summary>The in-app status page is shown whenever the RDP view is not full size (never on top of it: airspace).</summary>
    public bool IsStatusPageVisible => IsShown && !IsViewVisible;

    public bool CanReconnect => State is SessionState.Failed or SessionState.Disconnected;

    /// <summary>Connected, a reconnect starts the session afresh.</summary>
    public bool CanReconnectNow => CanReconnect || IsConnected;

    public bool CanDisconnect => State is SessionState.Connecting or SessionState.Connected or SessionState.Reconnecting;

    public string ConnectedForText => _connectedAt is { } since && IsConnected
        ? (DateTime.Now - since).ToString(DateTime.Now - since >= TimeSpan.FromHours(1) ? @"h\:mm\:ss" : @"mm\:ss", System.Globalization.CultureInfo.InvariantCulture)
        : StateText;

    public string StateText => State switch
    {
        SessionState.Preparing => "Preparing",
        SessionState.Connecting => "Connecting",
        SessionState.Connected => "Connected",
        SessionState.Reconnecting => "Reconnecting",
        SessionState.Disconnected => "Disconnected",
        SessionState.Failed => "Connection failed",
        _ => "Closed",
    };

    public string StatusPageTitle => State switch
    {
        SessionState.Failed => $"{Entry.Name}  ·  Not connected",
        SessionState.Disconnected when IsReopened => $"{Entry.Name}  ·  Not connected",
        SessionState.Disconnected => $"{Entry.Name}  ·  Disconnected",
        SessionState.Reconnecting => $"{Entry.Name}  ·  Connection lost",
        _ => $"{Entry.Name}  ·  Connecting",
    };

    /// <summary>A tab of the last time that has not connected yet.</summary>
    public bool IsReopened { get; private set; }

    public bool HasReason => !string.IsNullOrEmpty(ErrorText) && ErrorText != EndedHereText;

    public string ReconnectText => IsReopened ? "Connect" : "Reconnect";

    internal void MarkReopened()
    {
        IsReopened = true;
        OnPropertyChanged(nameof(ReconnectText));
        StatusText = "Not connected";
        State = SessionState.Disconnected;
    }

    /// <summary>The last disconnect, so the owner can decide what to ask (credentials, server identity).</summary>
    public DisconnectCategory? LastDisconnectCategory { get; private set; }

    /// <summary>Attempts made to restore the lost session (also counts over a session that breaks again at once).</summary>
    internal int RestoreAttempt { get; private set; }

    /// <summary>For the stress test, which breaks the session more often than the app would put up with.</summary>
    internal void ResetRestoreAttempts() => RestoreAttempt = 0;

    public string? ConnectAddress { get; private set; }

    public void Start(IRdpSessionHost host, PreparedConnection connection, SessionSecurity security)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(connection);
        DetachHost();
        _host = host;
        ConnectAddress = connection.ConnectAddress;
        Security = security;
        host.Connected += OnHostConnected;
        host.LoginCompleted += OnHostLoginCompleted;
        host.StatusChanged += OnHostStatusChanged;
        host.Disconnected += OnHostDisconnected;
        host.FullScreenRequested += OnHostFullScreenRequested;
        host.LeaveFullScreenRequested += OnHostLeaveFullScreenRequested;
        host.Diagnostic += OnHostDiagnostic;
        host.EngineReady += OnHostEngineReady;
        host.RemoteSizeChanged += OnHostRemoteSizeChanged;
        host.NetworkChanged += OnHostNetworkChanged;
        _engineReady = false;
        HostView = host.View;
        ErrorText = null;
        LastDisconnectCategory = null;
        StatusText = ConnectingText;
        State = SessionState.Connecting;
        Log.Information("Session {SessionId}: connecting to {Address} (identity: {Identity}, NLA enforced: {Nla})", SessionId, Address, security.Identity, security.NlaEnforced);
        host.Connect(connection);
    }

    /// <summary>A new attempt begins. A running engine is ended here, so its late "disconnected" can't end the new attempt.</summary>
    public void MarkPreparing(string text)
    {
        if (_host is not null)
        {
            _host.Disconnect();
            DetachHost();
        }

        Security = null; // belongs to the previous connection
        _ended = null;
        ConnectAddress = null;
        if (IsReopened)
        {
            IsReopened = false;
            OnPropertyChanged(nameof(ReconnectText));
        }

        State = SessionState.Preparing;
        StatusText = text;
    }

    /// <summary>
    /// Connects the lost session with the engine it already has: a new one per attempt leaves threads and handles behind that
    /// Windows doesn't give back.
    /// </summary>
    internal void Resume(PreparedConnection connection, SessionSecurity security)
    {
        Security = security;
        ConnectAddress = connection.ConnectAddress;
        _host?.Connect(connection);
    }

    internal void MarkRestoring(int attempt)
    {
        RestoreAttempt = attempt;
        StatusText = attempt <= 1 ? "Reconnecting..." : $"Reconnecting, attempt {attempt}...";
    }

    public void MarkFailed(string message)
    {
        DetachHost();
        ErrorText = message;
        StatusText = message;
        State = SessionState.Failed;
        RaiseDetails(); // the state may be the same, with another message
    }

    public void FocusSession() => _host?.Focus();

    public bool SendCtrlAltDel() => IsConnected && _host?.SendCtrlAltDel() == true;

    public void Close()
    {
        _host?.Disconnect();
        DetachHost();
        State = SessionState.Closed;
    }

    public void Disconnect()
    {
        if (State == SessionState.Reconnecting)
        {
            // There may be no engine at the moment, and no session to end: just stop trying.
            DetachHost();
            LastDisconnectCategory = DisconnectCategory.Ended;
            ErrorText = EndedHereText;
            State = SessionState.Disconnected;
        }
        else if (CanDisconnect)
        {
            _host?.Disconnect();
        }
    }

    /// <summary>Called every second by the views that show the time.</summary>
    internal void Tick()
    {
        OnPropertyChanged(nameof(ConnectedForText));
        OnPropertyChanged(nameof(DetailText));
    }

    public void Dispose()
    {
        _restoring?.Cancel();
        DetachHost();
    }

    private void OnHostEngineReady(object? sender, EventArgs e)
    {
        _engineReady = true;
        OnPropertyChanged(nameof(IsViewRealized));
    }

    partial void OnStateChanged(SessionState value)
    {
        if (value != SessionState.Reconnecting)
        {
            _restoring?.Cancel();
        }

        OnPropertyChanged(nameof(IsViewRealized));
        OnPropertyChanged(nameof(IsViewVisible));
        OnPropertyChanged(nameof(IsStatusPageVisible));
        OnPropertyChanged(nameof(CanReconnect));
        OnPropertyChanged(nameof(CanDisconnect));
        OnPropertyChanged(nameof(CanReconnectNow));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(StatusPageTitle));
        OnPropertyChanged(nameof(IsConnecting));
        OnPropertyChanged(nameof(IsReconnecting));
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(IsFailed));
        OnPropertyChanged(nameof(IsDisconnected));
        RaiseDetails();
        Tick();
        Owner.OnSessionStateChanged(this);
    }

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsShown));
        OnPropertyChanged(nameof(IsViewRealized));
        OnPropertyChanged(nameof(IsViewVisible));
        OnPropertyChanged(nameof(IsStatusPageVisible));
    }

    partial void OnEntryChanged(ConnectionEntry value)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Address));
        OnPropertyChanged(nameof(HasOwnAddress));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(StatusPageTitle));
        RaiseDetails();
    }

    private void OnHostConnected(object? sender, EventArgs e)
    {
        if (State == SessionState.Connecting)
        {
            StatusText = "Signing in...";
        }
    }

    private void OnHostLoginCompleted(object? sender, EventArgs e)
    {
        ErrorText = null;
        StatusText = "Connected";
        _connectedAt = DateTime.Now;
        State = SessionState.Connected;
        Log.Information("Session {SessionId}: signed in to {Address}", SessionId, Address);
    }

    private void OnHostStatusChanged(object? sender, string message)
    {
        Log.Information("Session {SessionId}: {Status}", SessionId, message);
        if (State == SessionState.Connecting)
        {
            StatusText = message; // later messages are engine internals ("Dynamic resolution update failed..."): log only
        }
    }

    private void OnHostDiagnostic(object? sender, string message) =>
        Log.Information("Session {SessionId}: {Diagnostic}", SessionId, message);

    private void OnHostRemoteSizeChanged(object? sender, PixelSize e)
    {
        RemoteSize = e;
        OnPropertyChanged(nameof(DisplayDetail));
    }

    // Ctrl+Alt+Break inside the session, or the engine following the app's own full screen. Only the visible tab counts.
    private void OnHostFullScreenRequested(object? sender, EventArgs e) => ForwardFullScreenRequest(enter: true);

    private void OnHostLeaveFullScreenRequested(object? sender, EventArgs e) => ForwardFullScreenRequest(enter: false);

    private void ForwardFullScreenRequest(bool enter)
    {
        if (IsDetached && enter && !Owner.IsArrangingFullScreen)
        {
            Dispatcher.UIThread.Post(() => Owner.ToggleFullScreenCommand.Execute(this)); // Ctrl+Alt+Break in its own window
        }
        else if (IsSelected && !Owner.IsArrangingFullScreen)
        {
            Dispatcher.UIThread.Post(() => Owner.OnEngineFullScreenRequest(enter));
        }
    }

    private void OnHostDisconnected(object? sender, SessionDisconnectedEventArgs e)
    {
        Log.Information(
            "Session {SessionId}: disconnected from {Address} reason={Reason} extended={Extended} category={Category} local={Local} message={Message}",
            SessionId, Address, e.Reason, e.ExtendedReason, e.Category, e.InitiatedLocally, e.Message);
        var connectedAt = _connectedAt;
        _connectedAt = null;
        _network = null;
        _ended = (DateTime.Now, connectedAt is { } since ? DateTime.Now - since : null, e.Reason, e.ExtendedReason);
        if (State == SessionState.Closed)
        {
            return;
        }

        LastDisconnectCategory = e.Category;
        ErrorText = e.InitiatedLocally ? EndedHereText
            : IsGatewayError(e.Reason) && Security is { IsThroughCyberArkGateway: true }
                ? "Refused by CyberArk gateway: access expired or no policy"
            : e.Reason == PasswordNeeded && Security is { IsThroughCyberArk: true }
                ? "Password required by server (NLA), not available via CyberArk"
            : e.Message ?? (e.Category == DisconnectCategory.SignInRefused
                ? "User name or password incorrect"
                : $"Connection ended (code {e.Reason})");
        switch (e.Category)
        {
            case DisconnectCategory.Lost when State is SessionState.Connected or SessionState.Reconnecting:
                BeginRestoring(connectedAt);
                break;
            case DisconnectCategory.Ended:
                State = SessionState.Disconnected;
                break;
            case DisconnectCategory.SignInRefused:
                State = SessionState.Failed;
                Dispatcher.UIThread.Post(() => _ = Owner.RetryAfterSignInFailedAsync(this, ErrorText));
                break;
            default:
                State = SessionState.Failed;
                break;
        }
    }

    /// <summary>The engine would have to ask for a password, which it may not (measured with tests/RDPManager.GatewayCheck).</summary>
    private const int PasswordNeeded = 7943;

    /// <summary>The engine's codes for a Remote Desktop gateway (0x03......); Windows' own text for them is a page long.</summary>
    private static bool IsGatewayError(int reason) => reason >> 24 == 3;

    /// <summary>The network failed under a signed-in session (or under an attempt to restore it): get it back.</summary>
    private void BeginRestoring(DateTime? connectedAt)
    {
        if (connectedAt is { } since && DateTime.Now - since >= StableAfter)
        {
            RestoreAttempt = 0;
        }

        _restoring?.Cancel();
        _restoring = new CancellationTokenSource();
        var token = _restoring.Token;
        StatusText = "Reconnecting...";
        State = SessionState.Reconnecting;
        Dispatcher.UIThread.Post(() => _ = Owner.RestoreSessionAsync(this, token)); // not inside the engine's own event
    }

    private void DetachHost()
    {
        if (_host is null)
        {
            return;
        }

        var host = _host;
        _host = null;
        host.Connected -= OnHostConnected;
        host.LoginCompleted -= OnHostLoginCompleted;
        host.StatusChanged -= OnHostStatusChanged;
        host.Disconnected -= OnHostDisconnected;
        host.FullScreenRequested -= OnHostFullScreenRequested;
        host.RemoteSizeChanged -= OnHostRemoteSizeChanged;
        host.NetworkChanged -= OnHostNetworkChanged;
        host.LeaveFullScreenRequested -= OnHostLeaveFullScreenRequested;
        host.EngineReady -= OnHostEngineReady;
        HostView = null;
        host.Dispose(); // the engine closes a little later and still reports that (Diagnostic stays connected)
    }
}
