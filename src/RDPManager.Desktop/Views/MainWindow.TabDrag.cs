using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.Services;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Views;

/// <summary>
/// Dragging a session in one movement of the mouse: a tab along the strip, a window outside it, a tab again back over it. The
/// main window has the mouse for the whole gesture, so there is one state to follow.
/// </summary>
public partial class MainWindow
{
    /// <summary>A smaller movement is a click.</summary>
    private const double DragStart = 6;

    /// <summary>
    /// How far outside the strip a tab becomes a window; it docks only inside, so it can't flicker at the edge.
    /// </summary>
    private const double TearOff = 24;

    private const double BarHeight = 36;

    private SessionViewModel? _dragSession;
    private bool _dragging;
    private Point _dragPressedAt;

    private PixelPoint? _tearOffAt;
    private SessionWindow? _dragWindow;

    private void StartTabDragTracking()
    {
        SessionTabs.SelectionChanged += OnTabChosen;
        SessionTabs.AddHandler(PointerPressedEvent, OnTabPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnTabDragMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, _) => EndTabDrag(), RoutingStrategies.Tunnel, handledEventsToo: true);
        SessionTabs.PointerCaptureLost += (_, _) => EndTabDrag();
    }

    /// <summary>A tab that changes places leaves the list for a moment; that is not the user choosing another one.</summary>
    private void OnTabChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (_viewModel is { IsMovingTab: false } viewModel && SessionTabs.SelectedItem is SessionViewModel session)
        {
            viewModel.SelectedSession = session;
        }
    }

    private void OnTabPressed(object? sender, PointerPressedEventArgs e)
    {
        EndTabDrag();
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is Visual source &&
            source.FindAncestorOfType<Button>(includeSelf: true) is null &&
            source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { DataContext: SessionViewModel session })
        {
            _dragSession = session;
            _dragPressedAt = e.GetPosition(this);
        }
    }

    private void OnTabDragMoved(object? sender, PointerEventArgs e)
    {
        if (_dragSession is null)
        {
            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            EndTabDrag(); // released where no window of ours saw it
            return;
        }

        var position = e.GetPosition(this);
        if (!_dragging && Math.Abs(position.X - _dragPressedAt.X) < DragStart && Math.Abs(position.Y - _dragPressedAt.Y) < DragStart)
        {
            return;
        }

        _dragging = true;
        if (e.Pointer.Captured != SessionTabs)
        {
            e.Pointer.Capture(SessionTabs); // its tab may go away under the pointer
        }

        DragTo(position);
        e.Handled = true;
    }

    /// <summary>The session follows the pointer: as a tab over the strip, as a window anywhere else.</summary>
    private void DragTo(Point position)
    {
        if (_viewModel is not { } viewModel || _dragSession is not { } session || !viewModel.Sessions.Contains(session))
        {
            EndTabDrag();
            return;
        }

        var pointer = this.PointToScreen(position);
        if (!session.IsDetached)
        {
            if (TabStrip.Inflate(TearOff).Contains(position))
            {
                viewModel.MoveTabTo(session, TabIndexAt(position));
                return;
            }

            _tearOffAt = pointer;
            viewModel.DetachSessionCommand.Execute(session);
            _tearOffAt = null;
            _dragWindow = SessionWindows.Find(w => w.Session == session);
        }
        else if (TabStrip.Contains(position) && NativeWindows.IsInFront(this, pointer, except: _dragWindow))
        {
            _dragWindow?.ReturnToMainWindow(TabIndexAt(position));
            _dragWindow = null;
        }
        else if (_dragWindow is { } dragged)
        {
            HoldAt(dragged, pointer);
        }
    }

    private void EndTabDrag()
    {
        var window = _dragWindow;
        (_dragSession, _dragWindow, _dragging) = (null, null, false);
        if (window is not null)
        {
            window.Activate(); // it opened without the keyboard, which it gets now
            window.Topmost = false; // stays in front of the main window
        }
    }

    /// <summary>The pointer holds the window in the middle of its title bar.</summary>
    private static void HoldAt(SessionWindow window, PixelPoint pointer) =>
        window.Position = pointer - PixelPoint.FromPoint(new Point((window.FrameSize?.Width ?? window.Width) / 2, BarHeight / 2), window.RenderScaling);

    /// <summary>The bar from the first tab to the buttons, where a session docks.</summary>
    private Rect TabStrip
    {
        get
        {
            if (!TopRight.IsEffectivelyVisible || TopRight.TranslatePoint(default, this) is not { } origin)
            {
                return default; // full screen: there are no tabs
            }

            var buttons = TopRight.Children.OfType<CaptionButtons>().FirstOrDefault()?.Bounds.X ?? TopRight.Bounds.Width;
            return new Rect(origin.X, origin.Y, Math.Max(0, buttons), BarHeight);
        }
    }

    private int TabIndexAt(Point position) =>
        SessionTabs.ItemsPanelRoot is TabStripPanel strip && this.TranslatePoint(position, strip) is { } inStrip ? strip.IndexAt(inStrip.X) : 0;

    internal List<SessionWindow> SessionWindows { get; } = [];

    /// <summary>
    /// Its own window opens in the same step, so the engine's window is moved and not re-created, and at the size the session
    /// had, so the resolution stays.
    /// </summary>
    private void OnSessionDetached(object? sender, SessionViewModel session)
    {
        var dragged = _tearOffAt is not null;
        var window = new SessionWindow(session)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = _reopen?.Position ?? (Position + new PixelPoint(48, 48)),
            ShowActivated = !dragged,
            Topmost = dragged, // until it is let go: the main window is the active one during the drag
        };
        window.SizeFor(_reopen?.Size ?? session.OwnWindowSize ?? DetachedSize(session));
        if (_tearOffAt is { } pointer)
        {
            HoldAt(window, pointer);
        }

        window.CarriedTo += OnSessionWindowCarried;
        window.Returned += (_, _) =>
        {
            Activate();
            Dispatcher.UIThread.Post(UpdateSessionClickTracking, DispatcherPriority.Background);
        };
        window.Closed += (_, _) => SessionWindows.Remove(window);
        SessionWindows.Add(window);
        window.Show();
        if (_tearOffAt is { } held)
        {
            HoldAt(window, held); // exactly, now that its frame is known
        }

        if (_reopen is { IsMaximized: true })
        {
            window.WindowState = WindowState.Maximized;
        }
    }

    /// <summary>A session's own window before full screen, to open it like that again.</summary>
    private sealed record OwnWindow(SessionViewModel Session, SessionViewModel? Selected, PixelPoint Position, Size? Size, bool IsMaximized);

    private OwnWindow? _fullScreenFrom;
    private OwnWindow? _reopen;

    /// <summary>
    /// There is one full screen, the main window's: the session goes there on the monitor it is on, and back into its own
    /// window afterwards.
    /// </summary>
    private void OnOwnWindowFullScreenRequested(object? sender, SessionViewModel session)
    {
        if (_viewModel is not { } viewModel || SessionWindows.Find(w => w.Session == session) is not { } window)
        {
            return;
        }

        var normal = window.WindowState == WindowState.Normal;
        var position = normal ? window.Position : (Screens.ScreenFromWindow(window)?.WorkingArea.Position ?? window.Position) + new PixelPoint(48, 48);
        _fullScreenFrom = new OwnWindow(session, viewModel.SelectedSession, position, normal ? window.SessionContent.Bounds.Size : null, window.IsMaximized);
        window.ReturnToMainWindow();
        viewModel.EnterFullScreen();
        if (!viewModel.IsFullScreen)
        {
            _fullScreenFrom = null;
        }
    }

    private void ReopenOwnWindow(OwnWindow own)
    {
        if (_viewModel is not { } viewModel || !viewModel.Tabs.Contains(own.Session))
        {
            return; // closed in full screen
        }

        _reopen = own;
        try
        {
            viewModel.DetachSessionCommand.Execute(own.Session);
        }
        finally
        {
            _reopen = null;
        }

        if (own.Selected is { } selected && viewModel.Tabs.Contains(selected))
        {
            viewModel.SelectedSession = selected;
        }
    }

    /// <summary>As large as it is now, unless that would be a window nearly the size of the screen.</summary>
    private Size DetachedSize(SessionViewModel session)
    {
        var size = session.HostView is { Bounds: { Width: > 1, Height: > 1 } bounds } ? bounds.Size : SessionArea.Bounds.Size;
        if (Screens.ScreenFromWindow(this) is not { } screen)
        {
            return size;
        }

        var area = screen.WorkingArea.Size.ToSize(screen.Scaling);
        return size.Width > area.Width * 0.8 || size.Height > area.Height * 0.85
            ? new Size(Math.Round(area.Width * 0.65), Math.Round(area.Height * 0.7))
            : size;
    }

    /// <summary>A session window is being moved by its title bar: over the strip it docks, and the drag goes on from there.</summary>
    private void OnSessionWindowCarried(object? sender, PixelPoint pointer)
    {
        if (sender is not SessionWindow { Session: { } session } window || _viewModel is null || WindowState == WindowState.Minimized)
        {
            return;
        }

        var position = this.PointToClient(pointer);
        if (!TabStrip.Contains(position))
        {
            window.CanDock = true; // a window that already covers the strip can still be taken away from it
        }
        else if (window.CanDock && NativeWindows.IsInFront(this, pointer, except: window))
        {
            window.StopMoving(() =>
            {
                window.ReturnToMainWindow(TabIndexAt(position));
                if (NativeWindows.IsLeftButtonDown)
                {
                    (_dragSession, _dragging) = (session, true);
                    NativeWindows.TakeMouse(this);
                }
            });
        }
    }
}
