using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using RDPManager.Core.Connections;
using RDPManager.Core.Sessions;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using RDPManager.Rdp;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>Every way a session can start, fail, break and end, driven through the real app with a simulated engine.</summary>
public sealed class SessionSimulationTests
{
    private static (TestContext Context, Simulation Simulation) Create(ConnectionSettings? settings = null)
    {
        var simulation = new Simulation();
        var library = new LibraryData
        {
            Connections =
            [
                new ConnectionEntry { Id = Guid.NewGuid(), Name = "One", Host = "One.corp", UserName = "admin", Overrides = settings ?? ConnectionSettings.Empty },
                new ConnectionEntry { Id = Guid.NewGuid(), Name = "Two", Host = "two.corp", UserName = "admin" },
            ],
        };
        var context = new TestContext(library, simulation.Services);
        context.Dialogs.OnPromptCredentials = p =>
        {
            p.Password = "secret";
            return true;
        };
        return (context, simulation);
    }

    private static SessionViewModel Connect(TestContext context, string name = "One")
    {
        context.ViewModel.ConnectCommand.Execute(context.ViewModel.FindConnectionNode(name));
        Dispatcher.UIThread.RunJobs();
        return context.ViewModel.Sessions.Single(s => s.Title == name);
    }

    private static SessionViewModel SignedIn(TestContext context, Simulation simulation, string name = "One")
    {
        var session = Connect(context, name);
        simulation.Engine.SignIn();
        Dispatcher.UIThread.RunJobs();
        return session;
    }
    [AvaloniaFact]
    public void TrustedServer_ConnectsWithoutQuestions_AndInsistsOnNla()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);

        Assert.Equal(SessionState.Connected, session.State);
        Assert.Empty(context.Dialogs.IdentityPrompts);
        Assert.Equal("192.0.2.10", simulation.Engine.Connection!.ConnectAddress);
        Assert.True(simulation.Engine.Connection.TrustServerIdentity);
        Assert.True(simulation.Engine.Connection.RequireNla);
        Assert.Equal("secret", simulation.Engine.Secret);
        Assert.True(simulation.Engine.Connection.Secret.IsEmpty); // zeroed after the engine took it
        Assert.Equal("1280 × 720", session.RemoteSizeText);
    }

    [AvaloniaFact]
    public void UnknownCertificate_Refused_NeverReachesTheEngine()
    {
        var (context, simulation) = Create();
        using var _ = context;
        simulation.Identity = () => Simulation.SelfSigned();
        var session = Connect(context);

        Assert.Equal(SessionState.Failed, session.State);
        Assert.Single(context.Dialogs.IdentityPrompts);
        Assert.Empty(simulation.Hosts);
    }

    [AvaloniaFact]
    public void RememberedCertificate_IsNotAskedAgain_ButAChangedOneIs()
    {
        var (context, simulation) = Create();
        using var _ = context;
        simulation.Identity = () => Simulation.SelfSigned("first");
        context.Dialogs.ServerIdentityResult = true;
        context.Dialogs.RememberIdentity = true;
        var session = SignedIn(context, simulation);
        Assert.Equal(ServerIdentityState.Remembered, session.Security!.Identity);
        Assert.False(context.Dialogs.IdentityPrompts[0].HasChanged);
        Assert.StartsWith("one.corp#", Assert.Single(context.Settings.Current.PinnedServerIdentities), StringComparison.Ordinal);

        simulation.Engine.Drop(3, 3);
        Connect(context);
        Assert.Single(context.Dialogs.IdentityPrompts);

        simulation.Engine.Drop(3, 3);
        simulation.Identity = () => Simulation.SelfSigned("second");
        context.Dialogs.ServerIdentityResult = false;
        Connect(context);
        Assert.Equal(2, context.Dialogs.IdentityPrompts.Count);
        Assert.True(context.Dialogs.IdentityPrompts[1].HasChanged);
        Assert.Equal(2, simulation.Hosts.Count); // refused: no third engine
    }

    [AvaloniaFact]
    public void AcceptedOnce_IsAskedAgainNextTime()
    {
        var (context, simulation) = Create();
        using var _ = context;
        simulation.Identity = () => Simulation.SelfSigned();
        context.Dialogs.ServerIdentityResult = true;
        var session = SignedIn(context, simulation);
        Assert.Equal(ServerIdentityState.AcceptedOnce, session.Security!.Identity);

        simulation.Engine.Drop(3, 3);
        Connect(context);
        Assert.Equal(2, context.Dialogs.IdentityPrompts.Count);
        Assert.Empty(context.Settings.Current.PinnedServerIdentities);
    }

    [AvaloniaFact]
    public void RequireVerifiedServer_RefusesEvenARememberedOne()
    {
        var (context, simulation) = Create(new ConnectionSettings { ServerAuthentication = ServerAuthenticationMode.Require });
        using var _ = context;
        var identity = Simulation.SelfSigned();
        simulation.Identity = () => identity;
        context.Settings.Update(s => s with { PinnedServerIdentities = [$"one.corp#{identity.Thumbprint}"] });
        var session = Connect(context);

        Assert.Equal(SessionState.Failed, session.State);
        Assert.Contains("Certificate refused", session.ErrorText, StringComparison.Ordinal);
        Assert.Empty(context.Dialogs.IdentityPrompts);
        Assert.Empty(simulation.Hosts);
    }

    [AvaloniaTheory]
    [InlineData(true, true, "No certificate check")]  // legacy security, no certificate
    [InlineData(false, true, "Unreachable: One.corp, port 3389")]
    [InlineData(false, false, "Host not found")]
    public void ComputerWithoutIdentity_NeverReachesTheEngine_AndTheAppSaysWhy(bool answered, bool nameFound, string expected)
    {
        var (context, simulation) = Create();
        using var _ = context;
        simulation.Resolve = (_, _) => new HostResolution(nameFound ? "192.0.2.10" : null, false);
        simulation.Identity = () => Simulation.Unreachable() with { Answered = answered };
        var session = Connect(context);

        Assert.Equal(SessionState.Failed, session.State);
        Assert.Contains(expected, session.ErrorText, StringComparison.Ordinal);
        Assert.Empty(simulation.Hosts); // the engine would show a Windows dialog
        Assert.Empty(context.Dialogs.IdentityPrompts);
        Assert.True(session.CanReconnect);
    }
    [AvaloniaFact]
    public void IpAddressThatDoesNotAnswer_IsNotCalledAnUnknownName()
    {
        var (context, simulation) = Create();
        using var _ = context;
        context.Library.Update(l => l with { Connections = [.. l.Connections.Select(c => c.Name == "One" ? c with { Host = "192.0.2.1" } : c)] });
        simulation.Resolve = (_, _) => new HostResolution(null, false);
        simulation.Identity = Simulation.Unreachable;
        Assert.Contains("Unreachable", Connect(context).ErrorText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void RefusedSignIn_SaysSo_EvenWhenWindowsGivesNoText()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = Connect(context);
        context.Dialogs.OnPromptCredentials = _ => false;
        simulation.Engine.Drop(2055);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("incorrect", session.ErrorText, StringComparison.Ordinal);
        Assert.Contains("incorrect", context.Dialogs.CredentialPrompts[^1].Notice, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Gateway_IsNeverBypassedByLocalLookups()
    {
        var (context, simulation) = Create(new ConnectionSettings { GatewayHost = "gw.corp" });
        using var _ = context;
        simulation.Resolve = (_, _) => throw new InvalidOperationException("must not look up locally");
        var session = SignedIn(context, simulation);

        Assert.Empty(simulation.IdentityChecks);
        Assert.Null(simulation.Engine.Connection!.ConnectAddress);
        Assert.False(simulation.Engine.Connection.TrustServerIdentity);
        Assert.Equal("gw.corp", session.Security!.Gateway);
    }

    [AvaloniaFact]
    public void SignedInAddress_IsRememberedForMissedLookups()
    {
        var (context, simulation) = Create();
        using var _ = context;
        SignedIn(context, simulation);
        Assert.Equal("192.0.2.10", context.Settings.Current.LastKnownAddresses["one.corp"]);

        simulation.Engine.Drop(3, 3);
        string? offered = null;
        simulation.Resolve = (_, last) =>
        {
            offered = last;
            return new HostResolution(last, true);
        };
        Connect(context);
        Assert.Equal("192.0.2.10", offered);
        Assert.Equal("192.0.2.10", simulation.Engine.Connection!.ConnectAddress);
    }

    [AvaloniaFact]
    public void FailedAttempt_DoesNotRememberTheAddress()
    {
        var (context, simulation) = Create();
        using var _ = context;
        Connect(context);
        simulation.Engine.Drop(516);
        Assert.Empty(context.Settings.Current.LastKnownAddresses);
    }

    [AvaloniaFact]
    public void CancelledSignIn_LeavesNoTab()
    {
        var (context, simulation) = Create();
        using var _ = context;
        context.Dialogs.OnPromptCredentials = _ => false;
        context.ViewModel.ConnectCommand.Execute(context.ViewModel.FindConnectionNode("One"));
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(context.ViewModel.Sessions);
        Assert.Empty(simulation.Hosts);
    }

    [AvaloniaFact]
    public void EngineThatCannotStart_ShowsWhy()
    {
        var (context, simulation) = Create();
        using var _ = context;
        simulation.EngineFailure = new DllNotFoundException("mstscax.dll");
        var session = Connect(context);
        Assert.Equal(SessionState.Failed, session.State);
        Assert.Contains("mstscax.dll", session.ErrorText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void ClosingTheTab_WhileLookingUp_StopsTheAttempt()
    {
        var (context, simulation) = Create();
        using var _ = context;
        simulation.Resolve = (_, _) =>
        {
            context.ViewModel.CloseSessionCommand.Execute(context.ViewModel.Sessions[0]);
            return new HostResolution("192.0.2.10", false);
        };
        context.ViewModel.ConnectCommand.Execute(context.ViewModel.FindConnectionNode("One"));
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(context.ViewModel.Sessions);
        Assert.Empty(simulation.IdentityChecks);
        Assert.Empty(simulation.Hosts);
    }
    [AvaloniaTheory]
    [InlineData(1, 0, SessionState.Disconnected)]   // local
    [InlineData(2, 12, SessionState.Disconnected)]  // signed out in the session
    [InlineData(3, 5, SessionState.Disconnected)]   // someone else took the session
    [InlineData(3, 3, SessionState.Disconnected)]   // idle limit of the server
    public void EveryEnd_KeepsTheTab_WithAReason_AndCanReconnect(int reason, int? extended, SessionState expected)
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        simulation.Engine.Drop(reason, extended);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(expected, session.State);
        Assert.False(string.IsNullOrWhiteSpace(session.ErrorText));
        Assert.True(session.IsStatusPageVisible);
        Assert.False(session.IsViewRealized);
        Assert.Single(context.ViewModel.Sessions);

        context.ViewModel.ReconnectCommand.Execute(session);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(SessionState.Connecting, session.State);
        Assert.Equal(2, simulation.Hosts.Count);
        Assert.True(simulation.Hosts[0].IsDisposed);
    }

    [AvaloniaTheory]
    [InlineData(2055)]
    [InlineData(2825)]
    [InlineData(3335)]
    [InlineData(3591)]
    [InlineData(3847)]
    public void RefusedSignIn_AsksInOurPrompt_PrefilledWithoutThePassword(int reason)
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = Connect(context);
        simulation.Engine.Drop(reason);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, context.Dialogs.CredentialPrompts.Count);
        Assert.Equal("admin", context.Dialogs.CredentialPrompts[1].UserName);
        Assert.True(context.Dialogs.CredentialPrompts[1].HasNotice);
        Assert.Equal(2, simulation.Hosts.Count);
        Assert.Equal(SessionState.Connecting, session.State);
    }

    [AvaloniaFact]
    public void LateEventsOfAClosedSession_AreIgnored()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        var engine = simulation.Engine;
        context.ViewModel.CloseSessionCommand.Execute(session);
        engine.Drop(3, 3);
        engine.LoseConnection();
        engine.RequestFullScreen();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(SessionState.Closed, session.State);
        Assert.True(engine.IsDisposed);
        Assert.False(context.ViewModel.IsFullScreen);
    }
    private static void Lose(Simulation simulation)
    {
        simulation.Engine.LoseConnection();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void LostConnection_IsShownAtOnce_AndRestoredWithoutQuestions()
    {
        var (context, simulation) = Create();
        using var _ = context;
        simulation.Identity = () => Simulation.SelfSigned();
        context.Dialogs.ServerIdentityResult = true; // accepted once, not remembered
        var session = SignedIn(context, simulation);

        simulation.HoldDelay = new TaskCompletionSource();
        simulation.Resolve = (_, _) => new HostResolution("192.0.2.77", false); // the computer has a new address
        Lose(simulation);
        Assert.Equal(SessionState.Reconnecting, session.State);
        Assert.True(session.IsStatusPageVisible);
        Assert.False(session.IsViewVisible);
        Assert.True(session.CanDisconnect);

        simulation.HoldDelay.SetResult();
        Dispatcher.UIThread.RunJobs();
        Assert.Single(simulation.Hosts); // the same engine connects again
        Assert.Equal(2, simulation.Engine.ConnectCalls);
        Assert.Equal(SessionState.Reconnecting, session.State); // until signed in
        Assert.Equal("secret", simulation.Engine.Secret);
        Assert.Equal("192.0.2.77", simulation.Engine.Connection!.ConnectAddress);
        Assert.True(simulation.Engine.Connection.RequireNla);

        simulation.Engine.SignIn();
        Assert.Equal(SessionState.Connected, session.State);
        Assert.True(session.IsViewVisible);
        Assert.Equal(ServerIdentityState.AcceptedOnce, session.Security!.Identity);
        Assert.Single(context.Dialogs.IdentityPrompts);
        Assert.Single(context.Dialogs.CredentialPrompts);
    }

    [AvaloniaFact]
    public void ServerAway_IsWaitedFor_WithGrowingPauses()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        var checks = 0;
        simulation.Identity = () => ++checks < 7 ? Simulation.Unreachable() : Simulation.Trusted();
        Lose(simulation);

        Assert.Equal([0, 1, 2, 3, 4, 5, 5], simulation.Delays.Select(d => (int)d.TotalSeconds));
        Assert.Equal(2, simulation.Engine.ConnectCalls); // the engine never connects to a computer that does not answer
        Assert.Contains("attempt 7", session.StatusText, StringComparison.Ordinal);
        simulation.Engine.SignIn();
        Assert.Equal(SessionState.Connected, session.State);
    }

    [AvaloniaFact]
    public void ServerGoneForGood_EndsWithAReason()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        simulation.Identity = Simulation.Unreachable;
        Lose(simulation);

        Assert.Equal(SessionState.Failed, session.State);
        Assert.Equal(20, simulation.Delays.Count);
        Assert.Contains("Reconnect failed", session.ErrorText, StringComparison.Ordinal);
        Assert.True(session.CanReconnect);
    }

    [AvaloniaFact]
    public void SessionThatKeepsBreaking_IsNotRetriedForever()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        for (var i = 0; i < 25 && session.State != SessionState.Failed; i++)
        {
            Lose(simulation);
            if (session.State == SessionState.Reconnecting)
            {
                simulation.Engine.SignIn(); // comes back, and breaks again at once
            }
        }

        Assert.Equal(SessionState.Failed, session.State);
        Assert.Equal(21, simulation.Hosts[0].ConnectCalls);
    }

    [AvaloniaFact]
    public void AnotherComputerAnswersAfterALoss_GetsNoPassword()
    {
        var (context, simulation) = Create();
        using var _ = context;
        simulation.Identity = () => Simulation.SelfSigned("real");
        context.Dialogs.ServerIdentityResult = true;
        var session = SignedIn(context, simulation);
        simulation.Identity = () => Simulation.SelfSigned("impostor");
        Lose(simulation);

        Assert.Equal(SessionState.Failed, session.State);
        Assert.Contains("certificate changed", session.ErrorText, StringComparison.Ordinal);
        Assert.Equal(1, simulation.Hosts[0].ConnectCalls);
    }

    [AvaloniaFact]
    public void Restoring_NeverWeakensTheSignInProtection()
    {
        var (context, simulation) = Create();
        using var _ = context;
        SignedIn(context, simulation);
        simulation.Identity = () => Simulation.Trusted() with { CanRequireNla = false };
        Lose(simulation);
        Assert.True(simulation.Engine.Connection!.RequireNla);
    }

    [AvaloniaFact]
    public void PasswordTypedAfterARefusedOne_IsKeptForRestoring()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var answers = new Queue<string>(["outdated", "secret"]);
        context.Dialogs.OnPromptCredentials = p =>
        {
            p.Password = answers.Dequeue();
            return true;
        };
        Connect(context);
        simulation.Engine.Drop(2825, 0, "Sign-in failed."); // the prompt comes again and answers "secret"
        Dispatcher.UIThread.RunJobs();
        simulation.Engine.SignIn();
        Lose(simulation);
        Assert.Equal(2, simulation.Engine.ConnectCalls);
        Assert.Equal("secret", simulation.Engine.Secret);
        Assert.Equal(2, context.Dialogs.CredentialPrompts.Count);
    }

    [AvaloniaFact]
    public void F5OnALiveSession_SignsInAgainWithoutAsking()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        context.ViewModel.ReconnectCommand.Execute(session);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(context.Dialogs.CredentialPrompts);
        Assert.Equal("secret", simulation.Engine.Secret);
    }

    [AvaloniaFact]
    public void TabsOfTheLastTime_ComeBackNotConnected_AndConnectWhenChosen()
    {
        var (context, simulation) = Create();
        using var _ = context;
        SignedIn(context, simulation, "One");
        Connect(context, "Two");
        context.ViewModel.CloseAllSessions();
        context.ViewModel.FlushStorage();
        Assert.Equal(2, context.Settings.Current.OpenTabs.Count);

        var next = new MainViewModel(context.Library, context.Settings, context.Dialogs, context.Paths, simulation.Services);
        next.InitializeAsync().GetAwaiter().GetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["One", "Two"], next.Sessions.Select(s => s.Title));
        Assert.All(next.Sessions, s => Assert.True(s.IsReopened && s.IsDisconnected));
        Assert.Equal(2, context.Dialogs.CredentialPrompts.Count); // nothing asked at start...
        next.ReconnectCommand.Execute(next.Sessions[0]);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3, context.Dialogs.CredentialPrompts.Count); // ...only when a tab is connected
        Assert.Equal("Reconnect", next.Sessions[0].ReconnectText);
    }

    [AvaloniaFact]
    public void ConnectAll_AsksOncePerAccount()
    {
        var simulation = new Simulation();
        var folder = Guid.NewGuid();
        var library = new LibraryData
        {
            Folders = [new Folder { Id = folder, Name = "Site" }],
            Connections =
            [
                new ConnectionEntry { Id = Guid.NewGuid(), Name = "A", Host = "a.corp", FolderId = folder, UserName = "admin" },
                new ConnectionEntry { Id = Guid.NewGuid(), Name = "B", Host = "b.corp", FolderId = folder, UserName = "admin" },
                new ConnectionEntry { Id = Guid.NewGuid(), Name = "C", Host = "c.corp", FolderId = folder },
                new ConnectionEntry { Id = Guid.NewGuid(), Name = "D", Host = "d.corp", FolderId = folder, UserName = "other" },
                new ConnectionEntry { Id = Guid.NewGuid(), Name = "Elsewhere", Host = "e.corp", UserName = "admin" },
            ],
        };
        using var context = new TestContext(library, simulation.Services);
        context.Dialogs.OnPromptCredentials = p =>
        {
            p.Password = "pw-" + p.UserName;
            return true;
        };

        var node = context.ViewModel.RootNodes.OfType<FolderNodeViewModel>().Single();
        context.ViewModel.ConnectFolderCommand.Execute(node);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["A", "B", "C", "D"], context.ViewModel.Sessions.Select(s => s.Title));
        Assert.Equal(["admin", "other"], context.Dialogs.CredentialPrompts.Select(p => p.UserName));
        Assert.Equal(["pw-admin", "pw-admin", "pw-admin", "pw-other"], simulation.Hosts.Select(h => h.Secret));
    }

    [AvaloniaFact]
    public void CtrlAltDel_GoesOnlyToAConnectedSession()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = Connect(context);
        context.ViewModel.SendCtrlAltDelCommand.Execute(session);
        Assert.Equal(0, simulation.Engine.CtrlAltDelCount); // still signing in

        simulation.Engine.SignIn();
        Dispatcher.UIThread.RunJobs();
        context.ViewModel.SendCtrlAltDelCommand.Execute(null); // the selected session
        Assert.Equal(1, simulation.Engine.CtrlAltDelCount);
    }

    [AvaloniaFact]
    public void SideBySide_ShowsEverySession_AndIsRemembered()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var one = SignedIn(context, simulation, "One");
        var two = SignedIn(context, simulation, "Two");
        var vm = context.ViewModel;
        Assert.Same(two, vm.SelectedSession);
        Assert.False(one.IsViewVisible); // as tabs only the selected session is on screen
        Assert.True(two.IsViewVisible);

        vm.ToggleSideBySideCommand.Execute(null);
        Assert.True(one.IsViewVisible && one.IsViewRealized);
        Assert.True(two.IsViewVisible);
        Assert.True(context.Settings.Current.SideBySide);

        vm.SelectedSession = one; // a click into its cell, or its tab
        Assert.True(one.IsViewVisible && two.IsViewVisible);

        vm.ToggleSideBySideCommand.Execute(null);
        Assert.False(two.IsViewVisible);
        Assert.False(context.Settings.Current.SideBySide);
    }

    [AvaloniaFact]
    public void SideBySide_ShowsTheStatusPageOfASessionThatIsNotSignedIn()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var one = SignedIn(context, simulation, "One");
        var two = Connect(context, "Two"); // still signing in
        context.ViewModel.IsSideBySide = true;
        context.ViewModel.SelectedSession = one;

        Assert.True(two.IsStatusPageVisible);
        Assert.False(two.IsViewVisible);
        Assert.True(one.IsViewVisible);
    }

    [AvaloniaFact]
    public void ASessionInItsOwnWindow_LeavesTheTabs_StaysConnected_AndComesBack()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var vm = context.ViewModel;
        var one = SignedIn(context, simulation, "One");
        var two = SignedIn(context, simulation, "Two");
        var detached = new List<SessionViewModel>();
        vm.SessionDetached += (_, s) => detached.Add(s);

        vm.DetachSessionCommand.Execute(two);
        Assert.Equal([two], detached);
        Assert.True(two.IsDetached);
        Assert.DoesNotContain(two, vm.Tabs);
        Assert.Contains(two, vm.Sessions);          // still open, still counted when the app is closed
        Assert.Same(one, vm.SelectedSession);       // the main window shows the next tab
        Assert.True(two.IsViewVisible);             // its own window shows it
        Assert.Equal(SessionState.Connected, two.State);
        Assert.Equal(2, vm.ActiveSessionCount);

        vm.NextTabCommand.Execute(null);            // tab switching stays inside the main window
        Assert.Same(one, vm.SelectedSession);
        vm.CloseOtherSessionsCommand.Execute(one);  // "close other tabs" doesn't reach other windows
        Assert.Contains(two, vm.Sessions);

        vm.AttachSession(two);
        Assert.False(two.IsDetached);
        Assert.Equal([one, two], vm.Tabs);
        Assert.Same(two, vm.SelectedSession);
        Assert.Equal(SessionState.Connected, two.State);
    }

    [AvaloniaFact]
    public void ConnectingToASessionInItsOwnWindow_BringsThatWindowForward()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var vm = context.ViewModel;
        var one = SignedIn(context, simulation, "One");
        SignedIn(context, simulation, "Two");
        vm.DetachSessionCommand.Execute(one);
        var shown = new List<SessionViewModel>();
        vm.SessionShowRequested += (_, s) => shown.Add(s);

        vm.ConnectCommand.Execute(vm.FindConnectionNode("One"));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([one], shown);
        Assert.Equal(2, vm.Sessions.Count); // no second session for the same connection
        Assert.DoesNotContain(one, vm.Tabs);
    }

    [AvaloniaFact]
    public void TheLastTabInItsOwnWindow_LeavesTheMainWindowEmpty_ButSaysWhere()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var vm = context.ViewModel;
        var one = SignedIn(context, simulation, "One");

        vm.DetachSessionCommand.Execute(one);

        Assert.Null(vm.SelectedSession);
        Assert.True(vm.ShowWelcome);
        Assert.Equal("All sessions in own windows", vm.WelcomeTitle);
        vm.CloseAllSessions();
        Assert.Equal(SessionState.Closed, one.State);
    }

    [AvaloniaFact]
    public void WindowsKeys_GoToTheSession_UnlessAFolderKeepsThemHere()
    {
        var (context, simulation) = Create(new ConnectionSettings { WindowsKeysInSession = false });
        using var _ = context;
        SignedIn(context, simulation, "One");
        Assert.False(simulation.Engine.Connection!.Settings.WindowsKeysInSession);
        SignedIn(context, simulation, "Two");
        Assert.True(simulation.Engine.Connection!.Settings.WindowsKeysInSession);
    }

    [AvaloniaFact]
    public void AfterDisconnecting_ThePasswordIsForgotten_AndAskedForAgain()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        context.ViewModel.DisconnectSessionCommand.Execute(session);
        Dispatcher.UIThread.RunJobs();
        context.ViewModel.ReconnectCommand.Execute(session);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, context.Dialogs.CredentialPrompts.Count);
    }

    [AvaloniaFact]
    public void PasswordChangedMeanwhile_IsAskedFor()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        Lose(simulation);
        context.Dialogs.OnPromptCredentials = _ => false;
        simulation.Engine.Drop(2825, 0, "Sign-in failed.");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(SessionState.Failed, session.State);
        Assert.Equal(2, context.Dialogs.CredentialPrompts.Count);
        Assert.Equal("admin", context.Dialogs.CredentialPrompts[1].UserName);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Restoring_CanBeStopped(bool engineRunning)
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        simulation.HoldDelay = engineRunning ? null : new TaskCompletionSource();
        Lose(simulation);
        var attempts = simulation.Engine.ConnectCalls;
        context.ViewModel.DisconnectSessionCommand.Execute(session);
        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.All(simulation.Hosts, h => Assert.True(h.IsDisposed));

        simulation.HoldDelay?.TrySetResult();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.Equal(attempts, simulation.Engine.ConnectCalls);
        Assert.Single(context.ViewModel.Sessions);
    }

    [AvaloniaFact]
    public void ClosingTheTab_WhileRestoring_StopsIt()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        simulation.HoldDelay = new TaskCompletionSource();
        Lose(simulation);
        context.ViewModel.CloseSessionCommand.Execute(session);
        simulation.HoldDelay.TrySetResult();
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(context.ViewModel.Sessions);
        Assert.Equal(1, simulation.Hosts[0].ConnectCalls);
    }

    [AvaloniaTheory]
    [InlineData(264)]  // timeout
    [InlineData(516)]  // refused
    [InlineData(2308)] // connection dropped
    [InlineData(2567)] // certificate refused by the engine
    [InlineData(2056)] // licensing
    [InlineData(99999)] // unknown code
    public void LossBeforeSigningIn_IsAFailure_NotARestore(int reason)
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = Connect(context);
        simulation.Engine.Drop(reason);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(SessionState.Failed, session.State);
        Assert.False(string.IsNullOrWhiteSpace(session.ErrorText));
        Assert.True(session.CanReconnect);
        Assert.Single(simulation.Hosts);
    }

    [AvaloniaFact]
    public void EngineMessages_DoNotReplaceTheStateOfALiveSession()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        simulation.Engine.Report("Dynamic resolution update failed: Catastrophic failure");
        Assert.Equal("Connected", session.StatusText);
    }

    [AvaloniaFact]
    public void ReconnectingALiveSession_SurvivesTheLateEndOfTheOldEngine()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        var old = simulation.Engine;
        old.DisconnectsLate = true;
        simulation.Resolve = (_, _) =>
        {
            old.FinishDisconnect();
            return new HostResolution("192.0.2.10", false);
        };
        context.ViewModel.ReconnectCommand.Execute(session);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(SessionState.Connecting, session.State);
        Assert.Equal(2, simulation.Hosts.Count);
        Assert.Equal(1, old.DisconnectCalls);
        Assert.True(old.IsDisposed);
    }
    [AvaloniaFact]
    public void ReconnectWhileConnecting_DoesNotStartASecondAttempt()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = Connect(context);
        context.ViewModel.ReconnectCommand.Execute(session);
        context.ViewModel.ConnectCommand.Execute(context.ViewModel.FindConnectionNode("One"));
        Dispatcher.UIThread.RunJobs();
        Assert.Single(simulation.Hosts);
        Assert.Single(context.ViewModel.Sessions);
    }
    [AvaloniaFact]
    public void FullScreen_SurvivesTheEnginesEcho()
    {
        var (context, simulation) = Create();
        using var _ = context;
        SignedIn(context, simulation);
        var vm = context.ViewModel;

        vm.ToggleFullScreenCommand.Execute(null);
        simulation.Engine.RequestFullScreen(); // the engine follows the window and reports it
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.IsFullScreen);

        vm.ExitFullScreenCommand.Execute(null);
        simulation.Engine.RequestLeaveFullScreen();
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.IsFullScreen);
    }

    [AvaloniaFact]
    public void CtrlAltBreak_TogglesFullScreen_AlsoOnAllMonitors()
    {
        var (context, simulation) = Create();
        using var _ = context;
        SignedIn(context, simulation);
        var vm = context.ViewModel;

        Press(enter: true);
        Assert.True(vm.IsFullScreen);
        Press(enter: false);
        Assert.False(vm.IsFullScreen);

        Press(enter: true);
        vm.ToggleSpanAllMonitorsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Press(enter: true); // spanning, the engine believes it is windowed and asks to enter
        Assert.False(vm.IsFullScreen);

        void Press(bool enter)
        {
            if (enter)
            {
                simulation.Engine.RequestFullScreen();
            }
            else
            {
                simulation.Engine.RequestLeaveFullScreen();
            }

            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void EngineRequests_DuringTheAppsOwnWindowChange_DoNotCount()
    {
        var (context, simulation) = Create();
        using var _ = context;
        SignedIn(context, simulation);
        var vm = context.ViewModel;
        vm.ToggleFullScreenCommand.Execute(null);

        vm.IsArrangingFullScreen = true;
        simulation.Engine.RequestLeaveFullScreen();
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.IsFullScreen);
    }

    [AvaloniaFact]
    public void BackgroundTabs_CannotChangeFullScreen()
    {
        var (context, simulation) = Create();
        using var _ = context;
        SignedIn(context, simulation);
        var background = simulation.Engine;
        SignedIn(context, simulation, "Two");
        background.RequestFullScreen();
        Dispatcher.UIThread.RunJobs();
        Assert.False(context.ViewModel.IsFullScreen);
    }

    [AvaloniaFact]
    public void FullScreen_ShowsOneSession_AndTheGridComesBackAfterwards()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var one = SignedIn(context, simulation);
        var two = SignedIn(context, simulation, "Two");
        var vm = context.ViewModel;
        vm.IsSideBySide = true;

        vm.ToggleFullScreenCommand.Execute(null);
        Assert.False(one.IsShown);
        Assert.True(two.IsViewVisible);

        vm.ExitFullScreenCommand.Execute(null);
        Assert.True(one.IsViewVisible && two.IsViewVisible);
    }

    [AvaloniaFact]
    public void FullScreen_EndsWithItsSession()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var session = SignedIn(context, simulation);
        var vm = context.ViewModel;
        vm.ToggleFullScreenCommand.Execute(null);

        session.Disconnect();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.False(vm.IsFullScreen);
    }

    [AvaloniaFact]
    public void FullScreen_EndedByWindows_BringsTheTitleBarBack()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var window = new MainWindow { DataContext = context.ViewModel };
        window.Show();
        SignedIn(context, simulation);
        context.ViewModel.ToggleFullScreenCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(WindowState.FullScreen, window.WindowState);
        Assert.False(window.TopRight.IsVisible);

        window.WindowState = WindowState.Normal; // as Windows does it, without asking the app
        Dispatcher.UIThread.RunJobs();
        Assert.False(context.ViewModel.IsFullScreen);
        Assert.True(window.TopRight.IsVisible);
        context.ViewModel.CloseAllSessions();
        window.Close();
    }
    [AvaloniaFact]
    public void Sessions_StartAtTheSizeOfTheSessionArea()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var window = new MainWindow { DataContext = context.ViewModel, Width = 1280, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        SignedIn(context, simulation);

        var connection = simulation.Engine.Connection!;
        Assert.InRange(connection.DesktopWidth, 900, 1000);
        Assert.InRange(connection.DesktopHeight, 700, 800);
        Assert.Equal(0, connection.DesktopWidth % 2);
        window.Close();
    }

    [AvaloniaFact]
    public void ForgettingAComputer_AppliesAfterSave()
    {
        var (context, _) = Create();
        using var __ = context;
        context.Settings.Update(s => s with { PinnedServerIdentities = ["a.corp#" + new string('a', 64), "b.corp#" + new string('b', 64)] });
        var settings = new SettingsViewModel(context.Settings.Current, context.Paths, context.ViewModel);
        Assert.Equal(["a.corp", "b.corp"], settings.PinnedServers.Select(p => p.Host));
        Assert.Equal("AA:AA:AA:AA:AA:AA:AA:AA", settings.PinnedServers[0].ShortThumbprint);

        settings.ForgetServerCommand.Execute(settings.PinnedServers[0]);
        Assert.Equal(2, context.Settings.Current.PinnedServerIdentities.Count);
        Assert.True(settings.TryComplete());

        // What changed behind the open dialog stays.
        context.Settings.Update(s => s with { LibraryPaneWidth = 333, LastUpdateCheck = DateTimeOffset.UnixEpoch });
        context.Settings.Update(settings.Result!);
        Assert.Equal("b.corp", Assert.Single(context.Settings.Current.PinnedServerIdentities).Split('#')[0]);
        Assert.Equal((333, DateTimeOffset.UnixEpoch), (context.Settings.Current.LibraryPaneWidth, context.Settings.Current.LastUpdateCheck));
    }

    /// <summary>The engine's window is drawn above everything, so even one point of it is a white dot on the status page.</summary>
    [AvaloniaFact]
    public void WhileConnecting_TheEnginesWindowIsOutsideTheVisibleArea()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var window = new MainWindow { DataContext = context.ViewModel, Width = 1280, Height = 800 };
        window.Show();
        Connect(context);
        var view = simulation.Engine.View;

        var place = view.TranslatePoint(default, window);
        Assert.True(place is { X: < -1000, Y: < -1000 }, $"the engine's window is at {place}");

        simulation.Engine.SignIn();
        Dispatcher.UIThread.RunJobs();
        place = view.TranslatePoint(default, window);
        Assert.True(place is { X: > 0, Y: > 0 } && view.Bounds.Width > 400, $"signed in it is at {place}, {view.Bounds.Size}");
        window.Close();
    }
}
