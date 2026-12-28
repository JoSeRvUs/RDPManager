using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RDPManager.Core.Connections;
using RDPManager.Core.Sessions;
using RDPManager.Desktop.Services;
using Serilog;

namespace RDPManager.Desktop.ViewModels;

// Open sessions: tabs, side by side, own windows, reconnecting.
public sealed partial class MainViewModel
{
    [RelayCommand]
    private async Task ConnectAsync(ConnectionNodeViewModel? node)
    {
        node ??= SelectedNode as ConnectionNodeViewModel;
        if (node is not null)
        {
            ShowInTree(node);
            await ConnectEntryAsync(node.Entry, reuse: null);
        }
    }

    /// <param name="entry">The connection.</param>
    /// <param name="reuse">The tab to connect in, or null for its own tab (an open one is reused).</param>
    /// <param name="signIn">Use this instead of asking (connecting a folder); otherwise the user is asked.</param>
    /// <returns>The sign-in used, or null when nothing was started (cancelled, or the connection is open already).</returns>
    private async Task<(string UserName, string? Domain, string Password)?> ConnectEntryAsync(
        ConnectionEntry entry, SessionViewModel? reuse, (string UserName, string? Domain, string Password)? signIn = null)
    {
        if (reuse is null && Sessions.FirstOrDefault(s => s.Entry.Id == entry.Id && s.State is not SessionState.Closed) is { } existing
            && (existing.IsConnected || existing.IsConnecting))
        {
            Show(existing);
            return null;
        }

        reuse ??= Sessions.FirstOrDefault(s => s.Entry.Id == entry.Id && s.CanReconnect);
        if (UsesCyberArk(entry))
        {
            await ConnectCyberArkAsync(entry, reuse);
            return null;
        }

        // A session that is still open (F5 on a live session) signs in again with what it has in memory.
        if (reuse is not null && _signIns.TryGetValue(reuse.SessionId, out var kept))
        {
            var (keptUser, keptDomain, keptPassword) = (kept.UserName, kept.Domain, kept.Secret.Reveal());
            reuse.Entry = entry;
            Show(reuse);
            reuse.MarkPreparing("Connecting...");
            await StartSessionAsync(reuse, entry, keptUser, keptDomain, keptPassword);
            return (keptUser, keptDomain, keptPassword);
        }

        var session = reuse ?? new SessionViewModel(this, entry);
        session.Entry = entry;
        session.MarkPreparing("Waiting for credentials...");
        if (reuse is null)
        {
            Sessions.Add(session);
        }

        Show(session);

        var credentials = signIn ?? await ResolveCredentialsAsync(entry);
        if (credentials is null)
        {
            if (reuse is null)
            {
                CloseSession(session);
            }
            else
            {
                session.MarkFailed("Cancelled");
            }

            return null;
        }

        if (Sessions.Contains(session))
        {
            await StartSessionAsync(session, entry, credentials.Value.UserName, credentials.Value.Domain, credentials.Value.Password);
        }

        return credentials;
    }

    /// <summary>Asks for the password in our own prompt; it is kept in memory while the session is open, never saved.</summary>
    private async Task<(string UserName, string? Domain, string Password)?> ResolveCredentialsAsync(
        ConnectionEntry entry, string? failureNotice = null, string? previousUser = null, string? previousDomain = null)
    {
        var inLibrary = Library.FindConnection(entry.Id) is not null;
        var prompt = new CredentialPromptViewModel(
            entry.Name, entry.DisplayAddress, previousUser ?? entry.UserName, previousDomain ?? entry.Domain, failureNotice, canRemember: inLibrary);
        if (!await _dialogs.PromptCredentialsAsync(prompt))
        {
            return null;
        }

        var userName = prompt.UserName.Trim();
        var domain = string.IsNullOrWhiteSpace(prompt.Domain) ? null : prompt.Domain.Trim();
        if (inLibrary && prompt.RememberUserName && !_library.IsReadOnly
            && (!string.Equals(entry.UserName, userName, StringComparison.Ordinal) || !string.Equals(entry.Domain, domain, StringComparison.Ordinal)))
        {
            // Only the name: the next prompt is filled in. Saved in the background, the connection must not wait for it.
            PatchConnection((Library.FindConnection(entry.Id) ?? entry) with { UserName = userName, Domain = domain });
        }

        return (userName, domain, prompt.Password);
    }

    /// <summary>Connects every connection directly in a folder. The password is asked once per account.</summary>
    [RelayCommand]
    private async Task ConnectFolderAsync(FolderNodeViewModel? folder)
    {
        folder ??= SelectedNode as FolderNodeViewModel;
        if (folder is null)
        {
            return;
        }

        var entries = Library.Connections.Where(c => c.FolderId == folder.Folder.Id)
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var typed = new List<(string? Account, string UserName, string? Domain, ProtectedSecret Secret)>();
        try
        {
            foreach (var entry in entries)
            {
                if (Sessions.Any(s => s.Entry.Id == entry.Id && (s.IsConnected || s.IsConnecting)))
                {
                    continue;
                }

                // A connection without a user name takes the first account typed; others need the same account.
                var account = AccountKey(entry.UserName, entry.Domain);
                var known = typed.FirstOrDefault(t => account is null || t.Account == account);
                var used = await ConnectEntryAsync(entry, reuse: null, known.Secret is null ? null : (known.UserName, known.Domain, known.Secret.Reveal()));
                if (UsesCyberArk(entry))
                {
                    if (!IsCyberArkSignedIn)
                    {
                        return; // the sign-in was cancelled: don't ask for the rest
                    }

                    continue;
                }

                if (used is null)
                {
                    return; // cancelled: don't ask for the rest
                }

                if (known.Secret is null)
                {
                    typed.Add((AccountKey(used.Value.UserName, used.Value.Domain), used.Value.UserName, used.Value.Domain, new ProtectedSecret(used.Value.Password)));
                }
            }
        }
        finally
        {
            foreach (var t in typed)
            {
                t.Secret.Dispose();
            }
        }
    }

    private static string? AccountKey(string? userName, string? domain) =>
        string.IsNullOrWhiteSpace(userName) ? null : $"{domain}\\{userName}".ToUpperInvariant();

    [RelayCommand]
    private async Task ReconnectAsync(SessionViewModel? session)
    {
        session ??= SelectedSession;
        if (session is null || session.IsConnecting)
        {
            return; // an attempt is already running
        }

        var entry = Library.FindConnection(session.Entry.Id) ?? session.Entry;
        await ConnectEntryAsync(entry, session);
    }

    [RelayCommand]
    private async Task EditSessionConnectionAsync(SessionViewModel? session)
    {
        session ??= SelectedSession;
        if (session is not null && Library.FindConnection(session.Entry.Id) is { } entry && EnsureWritable())
        {
            await EditConnectionAsync(entry);
        }
    }

    [RelayCommand]
    private void CloseSession(SessionViewModel? session)
    {
        session ??= SelectedSession;
        if (session is null)
        {
            return;
        }

        var index = Tabs.IndexOf(session);
        Log.Information("Closing tab {SessionId} ({Address})", session.SessionId, session.Address);
        session.Close();
        Sessions.Remove(session);
        if (SelectedSession == session || SelectedSession is null)
        {
            SelectedSession = Tabs.Count == 0 ? null : Tabs[Math.Clamp(index, 0, Tabs.Count - 1)];
        }

        RefreshLiveMarkers();
    }

    [RelayCommand]
    private void CloseOtherSessions(SessionViewModel? keep)
    {
        keep ??= SelectedSession;
        foreach (var session in Tabs.Where(s => s != keep).ToList())
        {
            CloseSession(session);
        }
    }

    /// <summary>The app's own full screen (the engine's full screen and its Windows bar are never used).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGridShown))]
    private bool _isFullScreen;

    /// <summary>Full screen shows one session, also when they are side by side in the window.</summary>
    partial void OnIsFullScreenChanged(bool value) => RefreshSessionLayout();

    /// <summary>Full screen is for a live session: when it ends, its page shows in the normal window.</summary>
    private void LeaveFullScreenWithoutSession()
    {
        if (IsFullScreen)
        {
            // Not inside the engine's own event; and closing a tab selects the next one first.
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (SelectedSession is null || SelectedSession.CanReconnect)
                {
                    IsFullScreen = false;
                }
            });
        }
    }

    [ObservableProperty]
    private bool _spanAllMonitors;

    [RelayCommand]
    private void ToggleFullScreen(SessionViewModel? session)
    {
        if (session is { IsDetached: true, IsConnected: true } && !IsFullScreen)
        {
            OwnWindowFullScreenRequested?.Invoke(this, session);
        }
        else if (IsFullScreen)
        {
            IsFullScreen = false;
        }
        else
        {
            if (session is not null && Tabs.Contains(session))
            {
                SelectedSession = session;
            }

            EnterFullScreen();
        }
    }

    /// <summary>
    /// True while the window is being rearranged for full screen. The engine follows the window and reports that like a
    /// key press, so its requests don't count during that time.
    /// </summary>
    internal bool IsArrangingFullScreen { get; set; }

    /// <summary>
    /// Ctrl+Alt+Break inside the session. The engine only knows one monitor, so it asks to enter when the app spans several.
    /// </summary>
    internal void OnEngineFullScreenRequest(bool enter)
    {
        if (!IsFullScreen)
        {
            if (enter)
            {
                EnterFullScreen();
            }
        }
        else if (!enter || SpanAllMonitors)
        {
            IsFullScreen = false;
        }
    }

    internal void EnterFullScreen()
    {
        if (!IsFullScreen && SelectedSession is { IsConnected: true } session)
        {
            SpanAllMonitors = Library.ResolveSettings(Library.FindConnection(session.Entry.Id) ?? session.Entry, AppDefaults).UseAllMonitors ?? false;
            IsFullScreen = true;
        }
    }

    [RelayCommand]
    private void ExitFullScreen() => IsFullScreen = false;

    [RelayCommand]
    private void ToggleSpanAllMonitors() => SpanAllMonitors = !SpanAllMonitors;

    private bool _isSideBySide;

    /// <summary>All open sessions share the session area in a grid; the selected one gets the keyboard.</summary>
    public bool IsSideBySide
    {
        get => _isSideBySide;
        set
        {
            if (SetProperty(ref _isSideBySide, value))
            {
                OnPropertyChanged(nameof(IsGridShown));
                RefreshSessionLayout();
                SaveSettings(s => s with { SideBySide = value });
            }
        }
    }

    public bool IsGridShown => IsSideBySide && !IsFullScreen;

    private void RefreshSessionLayout()
    {
        foreach (var session in Sessions)
        {
            session.OnLayoutChanged();
        }
    }

    [RelayCommand]
    private void ToggleSideBySide() => IsSideBySide = !IsSideBySide;

    [RelayCommand]
    private void DetachSession(SessionViewModel? session)
    {
        session ??= SelectedSession;
        if (session is null || session.IsDetached || !Tabs.Contains(session))
        {
            return;
        }

        if (IsFullScreen && SelectedSession == session)
        {
            IsFullScreen = false;
        }

        var index = Tabs.IndexOf(session);
        session.IsDetached = true;
        SyncTabs(); // its window leaves the main window here...
        if (SelectedSession == session || SelectedSession is null)
        {
            SelectedSession = Tabs.Count == 0 ? null : Tabs[Math.Clamp(index, 0, Tabs.Count - 1)];
        }

        Log.Information("Session {SessionId} moved to its own window", session.SessionId);
        SessionDetached?.Invoke(this, session); // ...and joins its own window in the same step
    }

    /// <summary>A tab changes places; the sessions themselves stay where they are.</summary>
    public void MoveTabTo(SessionViewModel session, int index)
    {
        var from = Tabs.IndexOf(session);
        var to = Math.Clamp(index, 0, Math.Max(0, Tabs.Count - 1));
        if (from < 0 || from == to)
        {
            return;
        }

        IsMovingTab = true;
        try
        {
            Tabs.Move(from, to);
        }
        finally
        {
            IsMovingTab = false;
        }
    }

    /// <summary>
    /// Back into the main window (its own window has let go of it first), at this place among the tabs or as the last one.
    /// </summary>
    public void AttachSession(SessionViewModel session, int? index = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!session.IsDetached || !Sessions.Contains(session))
        {
            return;
        }

        session.IsDetached = false;
        SyncTabs();
        SelectedSession = session;
        MoveTabTo(session, index ?? Tabs.Count - 1);
        Log.Information("Session {SessionId} back in the main window", session.SessionId);
    }

    private void Show(SessionViewModel session)
    {
        if (session.IsDetached)
        {
            SessionShowRequested?.Invoke(this, session);
        }
        else
        {
            SelectedSession = session;
        }
    }

    /// <summary>Tabs follow <see cref="Sessions"/>, without the detached ones; a new or returning tab goes last.</summary>
    private void SyncTabs()
    {
        foreach (var gone in Tabs.Where(t => t.IsDetached || !Sessions.Contains(t)).ToList())
        {
            Tabs.Remove(gone);
            Docked.Remove(gone);
        }

        foreach (var session in Sessions.Where(s => !s.IsDetached && !Tabs.Contains(s)).ToList())
        {
            Docked.Add(session);
            Tabs.Add(session);
        }

        OnPropertyChanged(nameof(HasSessions));
        OnPropertyChanged(nameof(ShowWelcome));
        OnPropertyChanged(nameof(WelcomeTitle));
    }

    [RelayCommand]
    private void NextTab() => MoveTab(+1);

    [RelayCommand]
    private void PreviousTab() => MoveTab(-1);

    private void MoveTab(int delta)
    {
        // Full screen only shows live sessions: going to another one would end it.
        var tabs = Tabs.Where(t => !IsFullScreen || t.IsConnected || t == SelectedSession).ToList();
        if (tabs.Count < 2 || SelectedSession is null || !tabs.Contains(SelectedSession))
        {
            return;
        }

        SelectedSession = tabs[(tabs.IndexOf(SelectedSession) + delta + tabs.Count) % tabs.Count];
    }

    [RelayCommand]
    private void SendCtrlAltDel(SessionViewModel? session) => (session ?? SelectedSession)?.SendCtrlAltDel();

    [RelayCommand]
    private void DisconnectSession(SessionViewModel? session)
    {
        session ??= SelectedSession;
        session?.Disconnect();
    }

    public int ActiveSessionCount => Sessions.Count(s => s.CanDisconnect);

    public void CloseAllSessions()
    {
        RecordOpenTabs();
        EndCyberArkSignIn();
        foreach (var session in Sessions.ToList())
        {
            session.Close();
        }

        Sessions.Clear();
    }

    partial void OnSelectedSessionChanged(SessionViewModel? oldValue, SessionViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }

        if (newValue is not null)
        {
            newValue.IsSelected = true;
        }

        LeaveFullScreenWithoutSession();
    }

    internal void OnSessionStateChanged(SessionViewModel session)
    {
        if (session.State == SessionState.Connected)
        {
            RememberAddress(session);
            RememberConnected(session);
        }

        if (session.State is SessionState.Connected or SessionState.Closed)
        {
            _lastAttempts.Remove(session.SessionId);
        }

        if (session.State == SessionState.Closed)
        {
            _cyberArkReasons.Remove(session.SessionId);
            _cyberArkFiles.Remove(session.SessionId);
        }

        if (session.State is SessionState.Failed or SessionState.Disconnected or SessionState.Closed)
        {
            ForgetSignIn(session);
        }

        if (session == SelectedSession)
        {
            LeaveFullScreenWithoutSession();
        }

        RefreshLiveMarkers();
    }

    private void OnSessionsChanged()
    {
        SyncTabs();
        if (Tabs.Count == 0)
        {
            IsFullScreen = false;
        }
    }

    /// <summary>State of the open session for each connection (for the status lights). Closed sessions are absent.</summary>
    private Dictionary<Guid, SessionState?> SessionStates()
    {
        var result = new Dictionary<Guid, SessionState?>();
        foreach (var session in Sessions.Where(s => s.State != SessionState.Closed))
        {
            result[session.Entry.Id] = session.State;
        }

        return result;
    }

    private void RefreshLiveMarkers()
    {
        var states = SessionStates();
        foreach (var node in EnumerateConnectionNodes(RootNodes).Concat(Favorites.Children))
        {
            node.SessionState = states.GetValueOrDefault(node.Entry.Id);
        }
    }

    private static IEnumerable<ConnectionNodeViewModel> EnumerateConnectionNodes(IEnumerable<LibraryNodeViewModel> nodes)
    {
        foreach (var node in nodes)
        {
            if (node is ConnectionNodeViewModel c)
            {
                yield return c;
            }
            else if (node.IsContainer)
            {
                foreach (var child in EnumerateConnectionNodes(node.ChildNodes))
                {
                    yield return child;
                }
            }
        }
    }
}
