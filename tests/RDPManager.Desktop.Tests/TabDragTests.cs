using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDPManager.Core.Connections;
using RDPManager.Core.Sessions;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>Dragging sessions between the tabs and windows of their own, with one movement of the (simulated) mouse.</summary>
public sealed class TabDragTests : IDisposable
{
    private readonly TestContext _context;
    private readonly MainWindow _window;
    private readonly List<SessionViewModel> _sessions = [];

    public TabDragTests()
    {
        var simulation = new Simulation();
        string[] names = ["One", "Two", "Three"];
        var library = new LibraryData { Connections = [.. names.Select(n => new ConnectionEntry { Id = Guid.NewGuid(), Name = n, Host = n + ".corp", UserName = "admin" })] };
        _context = new TestContext(library, simulation.Services);
        _context.Dialogs.OnPromptCredentials = p =>
        {
            p.Password = "secret";
            return true;
        };
        _window = new MainWindow { DataContext = _context.ViewModel, Width = 1280, Height = 800 };
        _window.Show();
        foreach (var name in names)
        {
            _context.ViewModel.ConnectCommand.Execute(_context.ViewModel.FindConnectionNode(name));
            Dispatcher.UIThread.RunJobs();
            simulation.Engine.SignIn();
            Dispatcher.UIThread.RunJobs();
            _sessions.Add(_context.ViewModel.SelectedSession!);
        }

        Settle();
    }

    private MainViewModel ViewModel => _context.ViewModel;

    public void Dispose()
    {
        foreach (var window in _window.SessionWindows.ToList())
        {
            window.Close();
        }

        ViewModel.CloseAllSessions();
        _window.Close();
        _context.Dispose();
    }

    private void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        _window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private Point TabCentre(int index)
    {
        var tab = _window.FindControl<ListBox>("SessionTabs")!.ContainerFromIndex(index)!;
        return tab.TranslatePoint(new Point(tab.Bounds.Width / 2, tab.Bounds.Height / 2), _window)!.Value;
    }

    private void Press(Point at) => _window.MouseDown(at, MouseButton.Left, RawInputModifiers.LeftMouseButton);

    private void Move(Point to)
    {
        _window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        Settle();
    }

    private void Release(Point at)
    {
        _window.MouseUp(at, MouseButton.Left);
        Settle();
    }

    [AvaloniaFact]
    public void AlongTheStrip_TheTabChangesPlaces_AndNoSessionIsTouched()
    {
        var views = _window.GetVisualDescendants().OfType<SessionView>().ToList();
        var selections = 0;
        ViewModel.PropertyChanged += (_, e) => selections += e.PropertyName == nameof(MainViewModel.SelectedSession) ? 1 : 0;

        Press(TabCentre(2));
        Move(TabCentre(1));
        Move(TabCentre(0));
        Release(TabCentre(0));

        Assert.Equal([_sessions[2], _sessions[0], _sessions[1]], ViewModel.Tabs);
        Assert.Same(_sessions[2], ViewModel.SelectedSession);
        Assert.Same(_sessions[2], _window.FindControl<ListBox>("SessionTabs")!.SelectedItem);
        Assert.Equal(0, selections); // it stayed selected all the time
        Assert.Equal(views, _window.GetVisualDescendants().OfType<SessionView>()); // the same views, in the same places
    }

    [AvaloniaFact]
    public void SideBySide_TheCellsFollowTheTabs()
    {
        ViewModel.IsSideBySide = true;
        Settle();
        ViewModel.MoveTabTo(_sessions[2], 0);
        Settle();

        var panel = _window.GetVisualDescendants().OfType<SessionLayoutPanel>().Single();
        var first = panel.Children.OrderBy(c => c.Bounds.Y).ThenBy(c => c.Bounds.X).First();
        Assert.Same(_sessions[2], first.DataContext);
    }

    [AvaloniaFact]
    public void OutOfTheStrip_ItIsAWindowThatStaysUnderThePointer_AndBackOverTheStripATab_InOneMovement()
    {
        var session = _sessions[1];
        var size = _window.GetVisualDescendants().OfType<SessionView>().First(v => v.IsEffectivelyVisible).Bounds.Size;
        Press(TabCentre(1));
        Move(new Point(600, 200));

        var window = Assert.Single(_window.SessionWindows);
        Assert.Same(session, window.Session);
        Assert.DoesNotContain(session, ViewModel.Tabs);
        Assert.Equal(SessionState.Connected, session.State);
        window.UpdateLayout();
        Assert.Equal(size, window.GetVisualDescendants().OfType<SessionView>().Single().Bounds.Size); // no new resolution

        // Held in the middle of its title bar, in front of everything until it is let go.
        var held = _window.PointToScreen(new Point(600, 200)) - window.Position;
        Assert.InRange(held.X, ((window.FrameSize?.Width ?? window.Width) / 2) - 1, ((window.FrameSize?.Width ?? window.Width) / 2) + 1);
        Assert.Equal(18, held.Y);
        Assert.True(window.Topmost);

        var before = window.Position;
        Move(new Point(700, 260));
        Assert.Equal(before + new PixelPoint(100, 60), window.Position);

        Move(TabCentre(0));
        Assert.Empty(_window.SessionWindows);
        Assert.Equal([session, _sessions[0], _sessions[2]], ViewModel.Tabs); // where it was dropped, not at the end
        Assert.Same(session, ViewModel.SelectedSession);

        Move(new Point(600, 300)); // still the same movement: out again
        Assert.Single(_window.SessionWindows);
        Release(new Point(600, 300));
        Assert.False(Assert.Single(_window.SessionWindows).Topmost);
        Assert.Equal(SessionState.Connected, session.State);

        Move(TabCentre(0)); // the button is up: nothing follows the pointer any more
        Assert.Single(_window.SessionWindows);
    }

    [AvaloniaFact]
    public void InFullScreen_TheArrowsGoToLiveSessionsOnly()
    {
        ViewModel.SelectedSession = _sessions[0];
        _sessions[1].Disconnect();
        Settle();
        ViewModel.IsFullScreen = true;
        Settle();

        ViewModel.NextTabCommand.Execute(null);
        Assert.Same(_sessions[2], ViewModel.SelectedSession);
        ViewModel.NextTabCommand.Execute(null);
        Assert.Same(_sessions[0], ViewModel.SelectedSession);
        ViewModel.PreviousTabCommand.Execute(null);
        Assert.Same(_sessions[2], ViewModel.SelectedSession);
        Assert.True(ViewModel.IsFullScreen);
        ViewModel.IsFullScreen = false;
        Settle();
    }

    [AvaloniaFact]
    public void EveryWindow_HasTheSameActions_InTheSameOrder()
    {
        ViewModel.DetachSessionCommand.Execute(_sessions[0]);
        ViewModel.IsFullScreen = true;
        Settle();
        Window[] windows = [_window, Assert.Single(_window.SessionWindows), _window.FullScreenBarWindow!];
        foreach (var window in windows)
        {
            var tools = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("icon")).Select(b => ToolTip.GetTip(b) as string).ToList();
            var first = tools.IndexOf("Send Ctrl+Alt+Del");
            Assert.True(first >= 0, $"{window}");
            Assert.Equal(["Send Ctrl+Alt+Del", "Reconnect", "Disconnect"], tools.Skip(first).Take(3));
        }

        ViewModel.IsFullScreen = false;
        Settle();
    }

    [AvaloniaFact]
    public void TheTab_ShowsTheSessionsBasics_WhileThePointerIsOnIt()
    {
        var tab = _window.FindControl<ListBox>("SessionTabs")!.ContainerFromIndex(1)!.GetVisualDescendants().OfType<Grid>().First(g => g.ContextMenu is not null);
        var card = Assert.IsType<SessionCard>(ToolTip.GetTip(tab));
        ToolTip.SetIsOpen(tab, true);
        Settle();
        var texts = card.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        ToolTip.SetIsOpen(tab, false);

        Assert.Contains("Two", texts);
        Assert.Contains("Two.corp", texts);
        Assert.Contains("192.0.2.10:3389", texts);
        Assert.Contains("admin", texts);
        Assert.Contains(_sessions[1].Security!.SignInText, texts);
        Assert.Contains(texts, t => t!.StartsWith("simulated, self-signed", StringComparison.Ordinal));
        Assert.DoesNotContain("Port", texts); // connected: no question
        Assert.Matches(@"^\d\d:\d\d  ·  admin  ·  Two\.corp", _sessions[1].DetailText);
    }

    [AvaloniaFact]
    public void FullScreenFromItsOwnWindow_AndBackIntoIt()
    {
        ViewModel.SelectedSession = _sessions[2];
        ViewModel.DetachSessionCommand.Execute(_sessions[0]);
        var window = Assert.Single(_window.SessionWindows);
        window.SizeFor(new Size(640, 480));
        window.Position = new PixelPoint(300, 200);
        Settle();

        ViewModel.ToggleFullScreenCommand.Execute(_sessions[0]);
        Settle();
        Assert.True(ViewModel.IsFullScreen);
        Assert.Same(_sessions[0], ViewModel.SelectedSession);
        Assert.Empty(_window.SessionWindows);

        ViewModel.ExitFullScreenCommand.Execute(null);
        Settle();
        window = Assert.Single(_window.SessionWindows);
        Assert.Same(_sessions[0], window.Session);
        Assert.Equal(new PixelPoint(300, 200), window.Position);
        window.UpdateLayout();
        Assert.Equal(new Size(640, 480), window.SessionContent.Bounds.Size);
        Assert.Same(_sessions[2], ViewModel.SelectedSession);
        Assert.Equal(SessionState.Connected, _sessions[0].State);
        Assert.Equal(new Size(1280, 800), new Size(_window.Width, _window.Height));
    }

    [AvaloniaFact]
    public void AClickOrASmallSlip_OnlySelects()
    {
        var at = TabCentre(0);
        Press(at);
        Move(at + new Point(4, 3));
        Release(at + new Point(4, 3));

        Assert.Same(_sessions[0], ViewModel.SelectedSession);
        Assert.Equal(_sessions, ViewModel.Tabs);
        Assert.Empty(_window.SessionWindows);
    }

    [AvaloniaFact]
    public void BackInTheMainWindow_ItsOwnSizeIsKeptForTheNextTime()
    {
        ViewModel.DetachSessionCommand.Execute(_sessions[0]);
        var window = Assert.Single(_window.SessionWindows);
        (window.Width, window.Height) = (712, 542); // 700 × 500 for the session
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.ReturnToMainWindow();
        Settle();
        Assert.Same(_sessions[0], ViewModel.Tabs[^1]);

        ViewModel.DetachSessionCommand.Execute(_sessions[0]);
        window = Assert.Single(_window.SessionWindows);
        window.UpdateLayout();
        Assert.Equal(new Size(700, 500), window.GetVisualDescendants().OfType<SessionView>().Single().Bounds.Size);
    }
}
