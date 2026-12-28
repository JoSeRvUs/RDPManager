using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using RDPManager.Core.Sessions;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using Serilog;

namespace RDPManager.Desktop.Services;

/// <summary>
/// End-to-end test against a real Remote Desktop host, started by tools/Run-E2E.ps1. Every step logs "E2E PASS/FAIL ..." and
/// captures the window's real pixels.
/// </summary>
internal static class E2EScenario
{
    public const string ScenarioVariable = "RDPMANAGER_SCENARIO";

    /// <summary>Where faults are ordered: the fault proxy (scenario "network") or tools/Run-E2E.ps1, which controls the host (scenario "server").</summary>
    private const string ProxyControlVariable = "RDPMANAGER_E2E_PROXY_CONTROL";

    public static bool IsEnabled => Environment.GetEnvironmentVariable(ScenarioVariable) is "e2e" or "network" or "server" or "stress" or "exit";

    /// <summary>Set to false to skip the full-screen steps (they briefly cover the primary monitor).</summary>
    private static bool IncludeFullScreen => Environment.GetEnvironmentVariable("RDPMANAGER_E2E_FULLSCREEN") != "0";

    private static int _passed;
    private static int _failed;

    public static async Task RunAsync(MainWindow window, MainViewModel vm, string directory)
    {
        Directory.CreateDirectory(directory);
        Log.Information("E2E start");
        try
        {
            await (Environment.GetEnvironmentVariable(ScenarioVariable) switch
            {
                "network" => RunNetworkStepsAsync(window, vm, directory),
                "server" => RunServerStepsAsync(window, vm, directory),
                "stress" => RunStressStepsAsync(window, vm),
                "exit" => RunExitStepsAsync(vm),
                _ => RunStepsAsync(window, vm, directory),
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or COMException or NullReferenceException or IOException or System.Net.Sockets.SocketException)
        {
            Fail("scenario aborted", ex.ToString());
        }

        Log.Information("E2E DONE passed={Passed} failed={Failed}", _passed, _failed);
    }

    private static async Task RunStepsAsync(MainWindow window, MainViewModel vm, string dir)
    {
        // 1. Connect: the password is typed into OUR prompt (ScenarioDialogs). An unverified certificate goes through
        //    OUR dialog too (ScenarioDialogs accepts).
        var target = await ConnectAsync(vm, "E2E target");
        var connected = await WaitAsync(() => target.State is SessionState.Connected, 60);
        Capture(window, dir, "e2e-01-connected");
        Check("connect with the password typed into our prompt", connected && target.State == SessionState.Connected, $"state={target.State} error={target.ErrorText}");
        Check("certificate question answered in our own dialog", ScenarioDialogs.IdentityPrompts > 0, $"identity prompts={ScenarioDialogs.IdentityPrompts}");
        Check("the engine showed no dialog of its own", RDPManager.Rdp.RdpSessionHost.UnexpectedDialogCount == 0, $"engine dialogs={RDPManager.Rdp.RdpSessionHost.UnexpectedDialogCount}");
        if (target.State != SessionState.Connected)
        {
            return;
        }

        await CheckResolutionAsync(vm, target, "the session starts at the size of the session area");
        Check("the sign-in is protected by NLA", target.Security is { NlaEnforced: true }, $"identity={target.Security?.Identity} nla={target.Security?.NlaEnforced}");
        await Task.Delay(4000); // let the remote desktop draw
        Capture(window, dir, "e2e-02-desktop");

        // 2. Window resize: the remote resolution follows (FitToWindow).
        window.Width = 1100;
        window.Height = 700;
        await CheckResolutionAsync(vm, target, "the resolution follows the window");
        await Task.Delay(1500);
        Capture(window, dir, "e2e-03-resized");
        Check("session survives a window resize", target.State == SessionState.Connected, $"state={target.State}");

        // 3. Side panel hidden: the session gets the full width.
        vm.ToggleLibraryCommand.Execute(null);
        await CheckResolutionAsync(vm, target, "the resolution follows the hidden side panel");
        await Task.Delay(1500);
        Capture(window, dir, "e2e-04-panel-hidden");
        vm.ToggleLibraryCommand.Execute(null);
        await Task.Delay(1500);

        // 4. Our own full screen and our own bar (no engine full screen, no Windows bar).
        if (IncludeFullScreen)
        {
            vm.ToggleFullScreenCommand.Execute(null);
            await Task.Delay(2500);
            await CheckResolutionAsync(vm, target, "the resolution follows full screen");
            Capture(window, dir, "e2e-05-fullscreen");
            if (window.FullScreenBarWindow is { } bar)
            {
                Capture(bar, dir, "e2e-05b-fullscreen-bar");
            }

            Check("full screen is the app's own mode", vm.IsFullScreen && window.WindowState == WindowState.FullScreen, $"vm={vm.IsFullScreen} window={window.WindowState}");
            if (window.Screens.ScreenCount > 1)
            {
                vm.ToggleSpanAllMonitorsCommand.Execute(null);
                await Task.Delay(2500);
                await CheckResolutionAsync(vm, target, "the resolution follows full screen on all monitors");
                var all = window.Screens.All.Aggregate(default(PixelRect), (union, s) => union.Union(s.Bounds)).Size;
                Check("full screen spans all monitors", vm is { IsFullScreen: true, SpanAllMonitors: true } && target.RemoteSize == all, $"vm={vm.IsFullScreen} remote={target.RemoteSize} monitors={all}");
                Capture(window, dir, "e2e-05c-all-monitors");
                vm.ToggleSpanAllMonitorsCommand.Execute(null);
                await Task.Delay(1500);
                await CheckResolutionAsync(vm, target, "back to one monitor");
                Check("still full screen on one monitor", vm.IsFullScreen && window.WindowState == WindowState.FullScreen, $"vm={vm.IsFullScreen} window={window.WindowState}");
            }

            vm.ExitFullScreenCommand.Execute(null);
            await Task.Delay(2500);
            await CheckResolutionAsync(vm, target, "the resolution returns after full screen");
            if (DiagnosticHooks.StartOffScreen)
            {
                window.Position = DiagnosticHooks.OffScreen;
            }

            Capture(window, dir, "e2e-06-fullscreen-left");
            Check("leaving full screen restores the window", !vm.IsFullScreen && window.WindowState == WindowState.Normal && target.State == SessionState.Connected,
                $"vm={vm.IsFullScreen} window={window.WindowState} state={target.State}");
        }

        // 5. Disconnect keeps the tab; reconnect reuses it.
        vm.DisconnectSessionCommand.Execute(target);
        await WaitAsync(() => target.State == SessionState.Disconnected, 20);
        Capture(window, dir, "e2e-07-disconnected");
        Check("disconnect keeps the tab with a status page", target.State == SessionState.Disconnected && vm.Sessions.Contains(target), $"state={target.State}");

        await vm.ReconnectCommand.ExecuteAsync(target);
        await WaitAsync(() => target.State is SessionState.Connected or SessionState.Failed, 60);
        await Task.Delay(2000);
        Capture(window, dir, "e2e-08-reconnected");
        Check("reconnect", target.State == SessionState.Connected, $"state={target.State} error={target.ErrorText}");

        // 6. Wrong password: the server refuses, OUR sign-in prompt opens again (ScenarioDialogs captures and cancels it).
        var promptsBefore = ScenarioDialogs.CredentialPrompts + 1; // the first prompt is the sign-in itself
        var wrong = await ConnectAsync(vm, "E2E wrong password");
        await WaitAsync(() => wrong.State is SessionState.Failed or SessionState.Connected, 60);
        await WaitAsync(() => ScenarioDialogs.CredentialPrompts > promptsBefore, 10);
        Capture(window, dir, "e2e-09-wrong-password");
        Check("wrong password opens our own sign-in prompt again", wrong.State == SessionState.Failed && ScenarioDialogs.CredentialPrompts > promptsBefore,
            $"state={wrong.State} category={wrong.LastDisconnectCategory} prompts={ScenarioDialogs.CredentialPrompts - promptsBefore} error={wrong.ErrorText}");
        vm.CloseSessionCommand.Execute(wrong);

        // 7. Unreachable targets fail with a clear page and no Windows dialog.
        var refused = await ConnectAsync(vm, "E2E refused port");
        await WaitAsync(() => refused.State is SessionState.Failed or SessionState.Disconnected, 60);
        Capture(window, dir, "e2e-10-refused");
        Check("refused port fails cleanly", refused.State == SessionState.Failed && refused.ErrorText?.Contains("Unreachable", StringComparison.Ordinal) == true, $"state={refused.State} error={refused.ErrorText}");
        vm.CloseSessionCommand.Execute(refused);

        var unknown = await ConnectAsync(vm, "E2E unknown host");
        await WaitAsync(() => unknown.State is SessionState.Failed or SessionState.Disconnected, 60);
        Capture(window, dir, "e2e-11-unknown-host");
        Check("unknown host fails cleanly", unknown.State == SessionState.Failed && unknown.ErrorText?.Contains("Host not found", StringComparison.Ordinal) == true, $"state={unknown.State} error={unknown.ErrorText}");
        vm.CloseSessionCommand.Execute(unknown);

        // 8. Search finds the same machine by its IP address.
        vm.SearchCommand.Execute(null);
        vm.SearchText = "E2E target (IP)";
        await Task.Delay(500);
        Check("search finds the connection", vm.SearchResults.Any(i => i.Title == "E2E target (IP)"), $"items={vm.SearchResults.Count}");
        vm.ClearSearchCommand.Execute(null);

        // 9. Side by side with one that could not connect. A real mouse click goes to the session's window, not the app, and
        // must still select it.
        var onScreen = window.Position;
        window.Position = new PixelPoint(100, 100);
        window.Activate();
        var neighbour = await ConnectAsync(vm, "E2E refused port");
        await WaitAsync(() => neighbour.State is SessionState.Failed or SessionState.Disconnected, 60);
        vm.IsSideBySide = true;
        await CheckResolutionAsync(vm, target, "side by side, the session follows its cell");
        Check("side by side shows both sessions", target.IsViewVisible && neighbour.IsStatusPageVisible, $"view={target.IsViewVisible} status page={neighbour.IsStatusPageVisible}");
        Capture(window, dir, "e2e-11c-side-by-side");
        vm.SelectedSession = neighbour;
        await Task.Delay(500);
        if (target.HostView is { } view)
        {
            ClickAt(view.PointToScreen(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2)));
        }

        Check("a click into a session selects it", await WaitAsync(() => vm.SelectedSession == target, 5), $"selected={vm.SelectedSession?.Title}");
        Capture(window, dir, "e2e-11d-side-by-side-clicked");
        vm.CloseSessionCommand.Execute(neighbour);
        vm.IsSideBySide = false;
        await CheckResolutionAsync(vm, target, "as a tab again, the session gets the whole area back");

        // 9b. Its own window: the session moves out of the main window and back without being re-created.
        var connectedBefore = target.ConnectedForText;
        vm.DetachSessionCommand.Execute(target);
        await Task.Delay(2500);
        var own = (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Windows
            .OfType<SessionWindow>().FirstOrDefault(w => w.Session == target);
        Check("a session moves into its own window and stays connected", own is not null && target.State == SessionState.Connected && !vm.Tabs.Contains(target),
            $"window={own is not null} state={target.State}");
        if (own is not null)
        {
            PixelSize OwnArea() => PixelSize.FromSize(own.SessionContent.Bounds.Size, own.RenderScaling);
            Check("its own window keeps the session's resolution", await WaitAsync(() => target.RemoteSize == OwnArea(), 6), $"remote={target.RemoteSize} area={OwnArea()}");
            Check("its own window is in front of the main window", own.IsActive && NativeWindows.IsInFront(own, own.PointToScreen(new Point(own.Bounds.Width / 2, 12)), except: null), $"active={own.IsActive}");
            Capture(own, dir, "e2e-11e-own-window");
            own.Width += 160;
            own.Height -= 80;
            await Task.Delay(600);
            Check("the session follows its own window's size", await WaitAsync(() => target.RemoteSize == OwnArea(), 6), $"remote={target.RemoteSize} area={OwnArea()}");
            if (IncludeFullScreen)
            {
                var (place, area) = (own.Position, OwnArea());
                vm.ToggleFullScreenCommand.Execute(target);
                await Task.Delay(2500);
                await CheckResolutionAsync(vm, target, "full screen from its own window");
                vm.ExitFullScreenCommand.Execute(null);
                await Task.Delay(2500);
                own = window.SessionWindows.Find(w => w.Session == target) ?? own;
                Check("after full screen it is in its own window again, where it was", window.SessionWindows.Count == 1 && own.Position == place && target.RemoteSize == area && target.State == SessionState.Connected,
                    $"windows={window.SessionWindows.Count} position={own.Position}/{place} remote={target.RemoteSize}/{area} state={target.State}");
            }

            own.ReturnToMainWindow();
            await Task.Delay(2500);
            Check("back in the main window, still connected", vm.Tabs.Contains(target) && vm.SelectedSession == target && target.State == SessionState.Connected,
                $"state={target.State} tab={vm.Tabs.Contains(target)}");
            await CheckResolutionAsync(vm, target, "back in the main window, the session gets the whole area");
            Log.Information("E2E connected for: before {Before}, after {After}", connectedBefore, target.ConnectedForText);
            Capture(window, dir, "e2e-11f-back-in-main-window");
        }

        // 9c. With the real mouse: the tab is pulled out, stays under the pointer, and its window is carried back.
        if (window.SessionTabs.ContainerFromItem(target) is { } tab)
        {
            var sizes = 0;
            void CountSizes(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => sizes += e.PropertyName == nameof(SessionViewModel.RemoteSize) ? 1 : 0;
            target.OwnWindowSize = null; // step 9b resized its window
            target.PropertyChanged += CountSizes;
            PixelPoint Below(int x, int y) => window.PointToScreen(new Point(400 + x, 200 + y));
            var strip = tab.PointToScreen(new Point(tab.Bounds.Width / 2, tab.Bounds.Height / 2));

            await DragAsync(strip, Below(0, 0), Below(120, 80));
            var dragged = window.SessionWindows.Find(w => w.Session == target);
            Check("dragging a tab out gives it its own window", dragged is not null && target.State == SessionState.Connected, $"window={dragged is not null} state={target.State}");
            if (dragged is not null)
            {
                var held = Below(120, 80) - dragged.Position;
                var middle = (dragged.FrameSize?.Width ?? dragged.Width) * dragged.RenderScaling / 2;
                Check("the pointer holds the window in the middle of its title bar", Math.Abs(held.X - middle) <= 2 && held.Y is > 0 and < 40, $"pointer in window={held} middle={middle}");
                await Task.Delay(500);
                Check("the window is in front of the main window", NativeWindows.IsInFront(dragged, Below(120, 80), except: null) && dragged.IsActive, $"active={dragged.IsActive}");
                await Task.Delay(1500);
                Capture(dragged, dir, "e2e-11g-dragged-out");
                var info = dragged.Header.Info;
                var name = info.PointToScreen(new Point(40, info.Bounds.Height / 2));
                for (var step = 10; step >= 0; step--)
                {
                    MoveTo(name + new PixelPoint(step * 3, 0)); // as a hand does it: one jump there gets lost between two messages
                    await Task.Delay(15);
                }

                Check("the session's name shows its card", await WaitAsync(() => ToolTip.GetIsOpen(info), 4),
                    $"pointer={NativeWindows.Pointer} name={name} over={info.IsPointerOver} in front={NativeWindows.IsInFront(dragged, name, except: null)} active={dragged.IsActive}");
                await Task.Delay(1100);
                if (ToolTip.GetTip(info) is Control card && TopLevel.GetTopLevel(card) is { } tip && tip != dragged)
                {
                    Capture(tip, dir, "e2e-11i-card");
                }

                await DragAsync(Below(120, 80), Below(160, 60), strip);
                await Task.Delay(300);
                Check("carried back over the tabs, it is a tab again", vm.Tabs.Contains(target) && window.SessionWindows.Count == 0 && target.State == SessionState.Connected,
                    $"tab={vm.Tabs.Contains(target)} windows={window.SessionWindows.Count} state={target.State}");
                await Task.Delay(1500);
                Check("out and back without a new resolution", sizes == 0, $"changes={sizes}");
                Capture(window, dir, "e2e-11h-docked");

                await DragAsync(strip, Below(0, 0), strip, Below(60, 40), strip);
                await Task.Delay(300);
                Check("out, in, out and in again in one movement", vm.Tabs.Contains(target) && window.SessionWindows.Count == 0 && target.State == SessionState.Connected,
                    $"tab={vm.Tabs.Contains(target)} windows={window.SessionWindows.Count} state={target.State}");

                await DragAsync(strip, Below(0, 0));
                await DragAsync(Below(0, 0), strip, Below(200, 100));
                await Task.Delay(300);
                var again = window.SessionWindows.Find(w => w.Session == target);
                Check("carried onto the tabs by its title bar and out again in one movement", again is not null && target.State == SessionState.Connected, $"window={again is not null} state={target.State}");
                again?.ReturnToMainWindow();
                await Task.Delay(1500);
            }

            target.PropertyChanged -= CountSizes;
        }

        // 9d. The full-screen bar, now that the app is the active one (it only comes while it is).
        if (IncludeFullScreen)
        {
            vm.SelectedSession = target;
            window.Activate();
            await Task.Delay(500);
            vm.ToggleFullScreenCommand.Execute(null);
            await Task.Delay(3000);
            if (window.FullScreenBarWindow is { } bar)
            {
                await CheckFullScreenBarAsync(window, bar, dir);
            }

            vm.ExitFullScreenCommand.Execute(null);
            await Task.Delay(1500);
        }

        window.Position = onScreen;

        // 10. Ctrl+Alt+Del: Windows' security screen appears in the session. The keys only go through while our window is the
        // active one.
        vm.SelectedSession = target;
        var position = window.Position;
        window.Position = new PixelPoint(100, 100);
        window.Activate();
        await Task.Delay(1500);
        Log.Information("E2E before Ctrl+Alt+Del: window active={Active} foreground is ours={Ours}", window.IsActive,
            window.TryGetPlatformHandle()?.Handle == GetForegroundWindow());
        var before = Capture(window, dir, "e2e-11a-before-ctrl-alt-del");
        var sent = target.SendCtrlAltDel();
        await Task.Delay(3000);
        var after = Capture(window, dir, "e2e-11b-ctrl-alt-del");
        window.Position = position;
        var share = ChangedShare(before, after);
        Check("Ctrl+Alt+Del reaches the engine", sent, "see the log for the reason");
        Check("Windows' security screen appears in the session", share > 0.3, $"changed={share:P0}");
        Check("the session is still connected after Ctrl+Alt+Del", target.State == SessionState.Connected, $"state={target.State}");

        // 11. Close the tab: the session ends without any Windows confirmation.
        vm.CloseSessionCommand.Execute(target);
        await Task.Delay(1500);
        Check("closing the tab ends the session", !vm.Sessions.Contains(target) && target.State == SessionState.Closed, $"state={target.State}");
        Capture(window, dir, "e2e-12-closed");
    }

    /// <summary>A real session through the fault proxy: slow, frozen and cut lines, a server that stays away, a taken-over session.</summary>
    private static async Task RunNetworkStepsAsync(MainWindow window, MainViewModel vm, string dir)
    {
        var target = await ConnectAsync(vm, "E2E target");
        await WaitAsync(() => target.State is SessionState.Connected or SessionState.Failed, 60);
        Check("connect through the proxy", target.State == SessionState.Connected, $"state={target.State} error={target.ErrorText}");
        if (target.State != SessionState.Connected)
        {
            return;
        }

        var lost = 0;
        target.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SessionViewModel.State))
            {
                Log.Information("E2E state {State}: {Status}", target.State, target.StatusText);
                lost += target.State == SessionState.Reconnecting ? 1 : 0;
            }
        };
        await Task.Delay(3000);

        await ProxyAsync("delay 200");
        window.Width = 1150;
        await CheckResolutionAsync(vm, target, "a slow line (400 ms) still follows the window");
        await ProxyAsync("delay 0");

        await ProxyAsync("freeze");
        await Task.Delay(5000);
        await ProxyAsync("resume");
        Check("a frozen line recovers", await WaitAsync(() => target.State == SessionState.Connected, 60), $"state={target.State} lost={lost}");

        lost = 0;
        var questions = ScenarioDialogs.CredentialPrompts + ScenarioDialogs.IdentityPrompts;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await ProxyAsync("cut");
        Check("a cut line shows Reconnecting", await WaitAsync(() => lost > 0, 20), $"state={target.State}");
        Capture(window, dir, "net-01-reconnecting");
        Check("a cut line comes back by itself", await WaitAsync(() => target.State == SessionState.Connected, 60), $"state={target.State} seconds={watch.Elapsed.TotalSeconds:F1} error={target.ErrorText}");
        await Task.Delay(2000);
        window.Width = 1250;
        await CheckResolutionAsync(vm, target, "the restored session follows the window");
        Capture(window, dir, "net-02-restored");

        lost = 0;
        await ProxyAsync("refuse");
        await ProxyAsync("cut");
        await WaitAsync(() => lost > 0, 20);
        await Task.Delay(8000);
        Check("a missing server is not shown as connected", target.State is SessionState.Reconnecting or SessionState.Failed, $"state={target.State} status={target.StatusText}");
        Capture(window, dir, "net-03-server-away");
        await ProxyAsync("accept");
        Check("the session returns with the server", await WaitAsync(() => target.State == SessionState.Connected, 90), $"state={target.State} error={target.ErrorText}");
        var asked = ScenarioDialogs.CredentialPrompts + ScenarioDialogs.IdentityPrompts - questions;
        Check("restoring asked nothing", asked == 0, $"questions={asked}");

        if (target.State == SessionState.Connected)
        {
            lost = 0;
            await ProxyAsync("refuse");
            await ProxyAsync("cut");
            await WaitAsync(() => lost > 0, 20);
            vm.DisconnectSessionCommand.Execute(target);
            Check("waiting can be given up", await WaitAsync(() => target.State == SessionState.Disconnected, 10), $"state={target.State}");
            await ProxyAsync("accept");
        }

        await vm.ReconnectCommand.ExecuteAsync(target);
        await WaitAsync(() => target.State is SessionState.Connected or SessionState.Failed, 60);
        Check("reconnect by hand", target.State == SessionState.Connected, $"state={target.State} error={target.ErrorText}");

        await Task.Delay(2000);
        var restarted = false;
        target.PropertyChanged += (_, e) => restarted |= e.PropertyName == nameof(SessionViewModel.State) && target.State == SessionState.Connecting;
        await vm.ReconnectCommand.ExecuteAsync(target);
        await WaitAsync(() => restarted && target.State is SessionState.Connected or SessionState.Failed, 60);
        await Task.Delay(1500); // a late end of the old engine must not matter
        Check("F5 on a live session starts it again", restarted && target.State == SessionState.Connected, $"restarted={restarted} state={target.State} error={target.ErrorText}");

        var other = await ConnectAsync(vm, "E2E target (IP)");
        await WaitAsync(() => other.State is SessionState.Connected or SessionState.Failed, 60);
        await WaitAsync(() => target.State != SessionState.Connected, 20);
        Check("a session taken over elsewhere ends without fighting back", other.State == SessionState.Connected && target.State == SessionState.Disconnected,
            $"first={target.State} ({target.ErrorText}) second={other.State}");
        Check("the engine showed no dialog of its own", RDPManager.Rdp.RdpSessionHost.UnexpectedDialogCount == 0, $"engine dialogs={RDPManager.Rdp.RdpSessionHost.UnexpectedDialogCount}");
    }

    /// <summary>The window is closed while sessions are open; tools/Run-E2E.ps1 then checks that the process ends.</summary>
    private static async Task RunExitStepsAsync(MainViewModel vm)
    {
        var target = await ConnectAsync(vm, "E2E target");
        await WaitAsync(() => target.State is SessionState.Connected, 60);
        Check("connected before closing the app", target.State == SessionState.Connected, $"state={target.State} error={target.ErrorText}");

        // In its own window: closing the main window must still end the app, that window included.
        vm.DetachSessionCommand.Execute(target);
        await Task.Delay(3000);
    }

    /// <summary>Loses and restores the same session again and again: races between the engine and the app show up here.</summary>
    private static async Task RunStressStepsAsync(MainWindow window, MainViewModel vm)
    {
        var rounds = int.TryParse(Environment.GetEnvironmentVariable("RDPMANAGER_E2E_ROUNDS"), out var wanted) ? wanted : 60;
        var start = System.Diagnostics.Process.GetCurrentProcess();
        Log.Information("E2E start: private {Private} MB, working set {WorkingSet} MB", start.PrivateMemorySize64 / 1048576, start.WorkingSet64 / 1048576);
        var target = await ConnectAsync(vm, "E2E target");
        await WaitAsync(() => target.State is SessionState.Connected or SessionState.Failed, 60);
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(5000);
            var idle = System.Diagnostics.Process.GetCurrentProcess();
            Log.Information("E2E idle: private {Private} MB, working set {WorkingSet} MB, .NET {Managed} MB", idle.PrivateMemorySize64 / 1048576, idle.WorkingSet64 / 1048576, GC.GetTotalMemory(false) / 1048576);
        }

        var restored = 0;
        for (var round = 1; round <= rounds && target.State == SessionState.Connected; round++)
        {
            await Task.Delay(round % 4 * 400); // at different moments after signing in
            target.ResetRestoreAttempts();
            if (round % 2 == 0)
            {
                window.Width = 1100 + (round % 5 * 60); // the engine is busy changing the resolution
            }

            if (round % 3 == 0)
            {
                await ProxyAsync("freeze");
                await Task.Delay(1500);
                await ProxyAsync("resume"); // a burst of late data, then the cut
            }

            await ProxyAsync("cut");
            await WaitAsync(() => target.State != SessionState.Connected, 10);
            await WaitAsync(() => target.State is SessionState.Connected or SessionState.Failed, 60);
            restored += target.State == SessionState.Connected ? 1 : 0;
            var now = System.Diagnostics.Process.GetCurrentProcess();
            Log.Information("E2E round {Round}: {State}, {Memory} MB, {Handles} handles, {Threads} threads", round, target.State, now.PrivateMemorySize64 / 1048576, now.HandleCount, now.Threads.Count);
        }

        Check("a session survives being lost again and again", restored == rounds, $"restored={restored} of {rounds} state={target.State} error={target.ErrorText}");
    }

    /// <summary>Other security settings and faults of the server itself.</summary>
    private static async Task RunServerStepsAsync(MainWindow window, MainViewModel vm, string dir)
    {
        var target = await ConnectAsync(vm, "E2E target");
        async Task<bool> SettledAsync() => await WaitAsync(() => target.State is SessionState.Connected or SessionState.Failed or SessionState.Disconnected, 90);
        async Task ReconnectAsync(string step)
        {
            await vm.ReconnectCommand.ExecuteAsync(target);
            await SettledAsync();
            Check(step, target.State == SessionState.Connected, $"state={target.State} identity={target.Security?.Identity} nla={target.Security?.NlaEnforced} error={target.ErrorText}");
            await Task.Delay(1500);
        }

        await SettledAsync();
        Check("connect", target is { State: SessionState.Connected, Security.NlaEnforced: true }, $"state={target.State} nla={target.Security?.NlaEnforced} error={target.ErrorText}");
        if (target.State != SessionState.Connected)
        {
            return;
        }

        await ProxyAsync("nla off");
        await ReconnectAsync("a server that doesn't require NLA");
        await ProxyAsync("layer negotiate");
        await ReconnectAsync("a server that negotiates its security");
        await ProxyAsync("layer legacy");
        await vm.ReconnectCommand.ExecuteAsync(target);
        await SettledAsync();
        Check("a server without certificate is refused, with a reason", target.State == SessionState.Failed && !string.IsNullOrWhiteSpace(target.ErrorText),
            $"state={target.State} identity={target.Security?.Identity} category={target.LastDisconnectCategory} error={target.ErrorText}");
        Capture(window, dir, "srv-01-legacy");
        await ProxyAsync("restore");
        await ReconnectAsync("back to the normal settings");

        await ProxyAsync("restart service");
        // Windows reports this like an administrator ending the session (reason 3, extended 1): the app must not fight that.
        Check("a session ended by the server is shown with a reason", await WaitAsync(() => target.State == SessionState.Disconnected, 20) && !string.IsNullOrWhiteSpace(target.ErrorText), $"state={target.State} error={target.ErrorText}");
        await Task.Delay(3000);
        await ReconnectAsync("F5 after the server ended the session");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        await ProxyAsync("block");
        Check("a silent network is noticed", await WaitAsync(() => target.State == SessionState.Reconnecting, 90), $"state={target.State} seconds={watch.Elapsed.TotalSeconds:F1}");
        Capture(window, dir, "srv-02-silent");
        await ProxyAsync("unblock");
        Check("the session returns after a silent network", await WaitAsync(() => target.State == SessionState.Connected, 90), $"state={target.State} error={target.ErrorText}");
        await Task.Delay(2000);

        await ProxyAsync("sign out");
        await WaitAsync(() => target.State != SessionState.Connected, 30);
        await Task.Delay(3000);
        Check("signing out ends the session for good", target.State == SessionState.Disconnected, $"state={target.State} error={target.ErrorText}");

        await ProxyAsync("deny");
        await vm.ReconnectCommand.ExecuteAsync(target);
        await SettledAsync();
        Check("Remote Desktop switched off is explained", target.State == SessionState.Failed && !string.IsNullOrWhiteSpace(target.ErrorText), $"state={target.State} category={target.LastDisconnectCategory} error={target.ErrorText}");
        Capture(window, dir, "srv-03-switched-off");
        await ProxyAsync("restore");
        await ReconnectAsync("Remote Desktop switched on again");

        watch.Restart();
        if (await ProxyAsync("reboot") == "ok")
        {
            Check("a restarting computer is noticed", await WaitAsync(() => target.State == SessionState.Reconnecting, 60), $"state={target.State}");
            Check("the session returns after a restart", await WaitAsync(() => target.State is SessionState.Connected or SessionState.Failed or SessionState.Disconnected, 420) && target.State == SessionState.Connected,
                $"state={target.State} seconds={watch.Elapsed.TotalSeconds:F0} error={target.ErrorText}");
            Capture(window, dir, "srv-04-after-restart");
        }

        Check("the engine showed no dialog of its own", RDPManager.Rdp.RdpSessionHost.UnexpectedDialogCount == 0, $"engine dialogs={RDPManager.Rdp.RdpSessionHost.UnexpectedDialogCount}");
    }

    private static async Task<string?> ProxyAsync(string command)
    {
        var port = int.Parse(Environment.GetEnvironmentVariable(ProxyControlVariable) ?? throw new InvalidOperationException("No proxy control port."), System.Globalization.CultureInfo.InvariantCulture);
        using var client = new System.Net.Sockets.TcpClient();
        await client.ConnectAsync("127.0.0.1", port);
        await using var writer = new StreamWriter(client.GetStream()) { AutoFlush = true };
        using var reader = new StreamReader(client.GetStream());
        await writer.WriteLineAsync(command);
        var result = await reader.ReadLineAsync();
        Log.Information("E2E fault {Command}: {Result}", command, result);
        return result;
    }

    /// <summary>The remote desktop must have exactly the pixels of the session area (no scaling, no scroll bars).</summary>
    private static async Task CheckResolutionAsync(MainViewModel vm, SessionViewModel session, string step)
    {
        PixelSize Area() => vm.SessionAreaPixels?.Invoke() ?? default;
        await Task.Delay(600); // the new layout must be in place, or the old size would match
        var ok = await WaitAsync(() => session.RemoteSize == Area(), 6);
        Check(step, ok, $"remote={session.RemoteSize} area={Area()}");
    }

    private static async Task<SessionViewModel> ConnectAsync(MainViewModel vm, string name)
    {
        var node = vm.FindConnectionNode(name) ?? throw new InvalidOperationException($"Test library has no connection named \"{name}\".");
        var before = vm.Sessions.ToList();
        _ = vm.ConnectCommand.ExecuteAsync(node);
        await WaitAsync(() => vm.Sessions.Except(before).Any() || vm.Sessions.Any(s => s.Entry.Id == node.Entry.Id), 10);
        return vm.Sessions.First(s => s.Entry.Id == node.Entry.Id);
    }

    private static async Task<bool> WaitAsync(Func<bool> condition, int seconds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(250);
        }

        return condition();
    }

    private static void Check(string name, bool ok, string detail)
    {
        if (ok)
        {
            _passed++;
            Log.Information("E2E PASS {Step} ({Detail})", name, detail);
        }
        else
        {
            Fail(name, detail);
        }
    }

    private static void Fail(string name, string detail)
    {
        _failed++;
        Log.Warning("E2E FAIL {Step} ({Detail})", name, detail);
    }

    private static void BlankSessions(TopLevel window, byte[] pixels, PixelRect frame)
    {
        foreach (var view in window.GetVisualDescendants().OfType<SessionView>().Where(v => v.DataContext is SessionViewModel { IsViewVisible: true }))
        {
            var area = new PixelRect(view.PointToScreen(default), PixelSize.FromSize(view.Bounds.Size, window.RenderScaling)).Intersect(frame);
            for (var y = area.Y - frame.Y; y < area.Bottom - frame.Y; y++)
            {
                pixels.AsSpan(((y * frame.Width) + area.X - frame.X) * 4, area.Width * 4).Fill(0x60);
            }
        }
    }

    /// <summary>
    /// Real pixels of a window, native child windows included, saved as a PNG in which the remote desktop is blanked. Returns
    /// them (BGRA, top row first), or null when the capture failed.
    /// </summary>
    public static byte[]? Capture(TopLevel window, string dir, string name)
    {
        try
        {
            if (window.TryGetPlatformHandle()?.Handle is not { } hwnd || hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect))
            {
                return null;
            }

            int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
            var screen = GetDC(IntPtr.Zero);
            var dc = CreateCompatibleDC(screen);
            var bitmap = CreateCompatibleBitmap(screen, width, height);
            var old = SelectObject(dc, bitmap);
            try
            {
                PrintWindow(hwnd, dc, 2); // PW_RENDERFULLCONTENT
                var info = new BitmapInfoHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
                var pixels = new byte[width * height * 4];
                _ = GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref info, 0);
                using var output = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                var saved = (byte[])pixels.Clone();
                BlankSessions(window, saved, new PixelRect(rect.Left, rect.Top, width, height));
                using (var buffer = output.Lock())
                {
                    for (var y = 0; y < height; y++)
                    {
                        Marshal.Copy(saved, y * width * 4, buffer.Address + (y * buffer.RowBytes), width * 4);
                    }
                }

#pragma warning disable CS0618 // PNG is the default encoder
                output.Save(Path.Combine(dir, name + ".png"));
#pragma warning restore CS0618
                return pixels;
            }
            finally
            {
                SelectObject(dc, old);
                DeleteObject(bitmap);
                DeleteDC(dc);
                _ = ReleaseDC(IntPtr.Zero, screen);
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException)
        {
            Log.Warning(ex, "E2E capture {Name} failed", name);
            return null;
        }
    }

    /// <summary>Share of pixels that clearly differ between two captures of the same size (0 to 1).</summary>
    private static double ChangedShare(byte[]? before, byte[]? after)
    {
        if (before is null || after is null || before.Length != after.Length || before.Length == 0)
        {
            return 0;
        }

        var changed = 0;
        for (var i = 0; i < before.Length; i += 4)
        {
            var difference = Math.Abs(before[i] - after[i]) + Math.Abs(before[i + 1] - after[i + 1]) + Math.Abs(before[i + 2] - after[i + 2]);
            if (difference > 60)
            {
                changed++;
            }
        }

        return changed / (before.Length / 4.0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetForegroundWindow();

    /// <summary>A real drag with the left button, in small steps as a hand would make it.</summary>
    private static Task DragAsync(params PixelPoint[] path) => Task.Run(() =>
    {
        _ = SetCursorPos(path[0].X, path[0].Y);
        Thread.Sleep(80);
        mouse_event(0x0002, 0, 0, 0, IntPtr.Zero); // MOUSEEVENTF_LEFTDOWN
        Thread.Sleep(60);
        foreach (var (from, to) in path.Zip(path.Skip(1)))
        {
            for (var step = 1; step <= 25; step++)
            {
                _ = SetCursorPos(from.X + ((to.X - from.X) * step / 25), from.Y + ((to.Y - from.Y) * step / 25));
                mouse_event(0x0001, 0, 0, 0, IntPtr.Zero); // MOUSEEVENTF_MOVE (no offset: the position is already set)
                Thread.Sleep(12);
            }

            Thread.Sleep(150);
        }

        mouse_event(0x0004, 0, 0, 0, IntPtr.Zero); // MOUSEEVENTF_LEFTUP
        Thread.Sleep(150);
    });

    /// <summary>A real left click at a screen point, as a person would make it.</summary>
    /// <summary>With the real mouse: the bar comes at the top edge, and a click on it neither closes it nor takes the keyboard.</summary>
    private static async Task CheckFullScreenBarAsync(MainWindow window, FullScreenBar bar, string dir)
    {
        var screen = window.Screens.ScreenFromWindow(window)?.Bounds ?? default;
        var foreground = GetForegroundWindow();
        Check("full screen is in front", foreground == window.TryGetPlatformHandle()?.Handle, "another program is in front");
        ClickAt(screen.Center); // into the session, as a person works in it
        await Task.Delay(500);
        var keyboard = KeyboardWindow();
        MoveTo(new PixelPoint(screen.Center.X, screen.Y));
        Check("the full-screen bar comes at the top edge", await WaitAsync(() => bar.IsShownNow, 3), "not shown");
        await Task.Delay(400);
        Check("nothing of the session shows above the bar", bar.Bar.PointToScreen(default).Y == screen.Y, $"bar={bar.Bar.PointToScreen(default)} screen={screen.Y}");
        ClickAt(bar.PinButton.PointToScreen(new Point(bar.PinButton.Bounds.Width / 2, bar.PinButton.Bounds.Height / 2)));
        await Task.Delay(300);
        MoveTo(screen.Center);
        await Task.Delay(2500);
        Check("a click pins the bar, and it stays", bar.IsShownNow && bar.PinButton.Classes.Contains("on"), $"shown={bar.IsShownNow} pinned={bar.PinButton.Classes.Contains("on")}");
        Check("the session keeps the keyboard", GetForegroundWindow() == foreground && KeyboardWindow() == keyboard && keyboard != foreground, $"active={GetForegroundWindow() == foreground} keyboard before={keyboard:X} after={KeyboardWindow():X}");
        Capture(bar, dir, "e2e-05d-bar-pinned");
        ClickAt(bar.PinButton.PointToScreen(new Point(bar.PinButton.Bounds.Width / 2, bar.PinButton.Bounds.Height / 2)));
        await Task.Delay(1000);
        Check("still there while the pointer is on it", bar.IsShownNow, "closed by the click");
        MoveTo(screen.Center);
        Check("unpinned, it leaves with the pointer", await WaitAsync(() => !bar.IsShownNow, 5), "still shown");
    }

    /// <summary>The window that gets what is typed.</summary>
    private static IntPtr KeyboardWindow()
    {
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(0, ref info) ? info.Focus : IntPtr.Zero;
    }

    private static void MoveTo(PixelPoint point) => _ = SetCursorPos(point.X, point.Y);

    private static void ClickAt(PixelPoint point)
    {
        _ = SetCursorPos(point.X, point.Y);
        mouse_event(0x0002, 0, 0, 0, IntPtr.Zero); // MOUSEEVENTF_LEFTDOWN
        mouse_event(0x0004, 0, 0, 0, IntPtr.Zero); // MOUSEEVENTF_LEFTUP
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size;
        public int Flags;
        public IntPtr Active;
        public IntPtr Focus;
        public IntPtr Capture;
        public IntPtr MenuOwner;
        public IntPtr MoveSize;
        public IntPtr Caret;
        public int CaretLeft;
        public int CaretTop;
        public int CaretRight;
        public int CaretBottom;
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extraInfo);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BitmapInfoHeader info, uint usage);
}

/// <summary>
/// Our own dialogs are really shown, captured, then answered with the test password from the environment. A prompt that comes
/// again after a refused sign-in is cancelled.
/// </summary>
internal sealed class ScenarioDialogs(IDialogService inner, string directory) : IDialogService
{
    public static int CredentialPrompts { get; private set; }

    public static int IdentityPrompts { get; private set; }

    public async Task<bool> PromptCredentialsAsync(CredentialPromptViewModel viewModel)
    {
        CredentialPrompts++;
        Log.Information("E2E our sign-in prompt shown: {Notice}", viewModel.Notice);
        await ShowAndCaptureAsync(new CredentialPromptWindow { DataContext = viewModel }, $"e2e-dialog-signin-{CredentialPrompts}");
        if (viewModel.HasNotice || Environment.GetEnvironmentVariable("E2E_PASSWORD") is not { Length: > 0 } password)
        {
            return false;
        }

        viewModel.Password = viewModel.Title.Contains("wrong password", StringComparison.OrdinalIgnoreCase)
            ? "definitely-wrong-" + Guid.NewGuid().ToString("N")[..6]
            : password;
        viewModel.RememberUserName = false;
        return viewModel.TryComplete();
    }

    public async Task<bool> ConfirmServerIdentityAsync(ServerIdentityViewModel viewModel)
    {
        IdentityPrompts++;
        Log.Information("E2E our server-identity dialog shown: certificate {Name}, problems {Problems}", viewModel.CertificateName, viewModel.ProblemText);
        await ShowAndCaptureAsync(new ServerIdentityWindow { DataContext = viewModel }, $"e2e-dialog-identity-{IdentityPrompts}");
        return true;
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive = false)
    {
        Log.Information("E2E confirm: {Title}", title);
        return Task.FromResult(true);
    }

    public Task ShowMessageAsync(string title, string message)
    {
        Log.Information("E2E message: {Title}: {Message}", title, message);
        return Task.CompletedTask;
    }

    public Task<bool> EditConnectionAsync(ConnectionEditorViewModel viewModel) => inner.EditConnectionAsync(viewModel);

    public Task<bool> EditFolderAsync(FolderEditorViewModel viewModel) => inner.EditFolderAsync(viewModel);

    public Task ShowSettingsAsync(SettingsViewModel viewModel) => inner.ShowSettingsAsync(viewModel);

    public void OpenFolder(string path) => inner.OpenFolder(path);

    public void OpenLink(Uri page) => Log.Information("E2E link to {Host}", page.Host); // a sign-in link is one-time: never logged whole

    public Task<bool> SignInToCyberArkAsync(CyberArkSignInViewModel viewModel) => inner.SignInToCyberArkAsync(viewModel);

    public Task<bool> ChooseCyberArkAccountAsync(CyberArkAccountPromptViewModel viewModel) => inner.ChooseCyberArkAccountAsync(viewModel);

    public Task<string?> AskTextAsync(string title, string message, string placeholder) => inner.AskTextAsync(title, message, placeholder);

    public Task<string?> PickSaveFileAsync(string title, string suggestedFileName) => inner.PickSaveFileAsync(title, suggestedFileName);

    public Task<IReadOnlyList<string>> PickOpenFilesAsync(string title) => inner.PickOpenFilesAsync(title);

    private async Task ShowAndCaptureAsync(Window dialog, string name)
    {
        DiagnosticHooks.PlaceOffScreen(dialog);
        dialog.Show();
        await Task.Delay(900);
        E2EScenario.Capture(dialog, directory, name);
        dialog.Close();
    }
}
