using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using RDPManager.Core.Sessions;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.Services;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Views;

/// <summary>A session in its own window. Closing it ends the session, as closing its tab would.</summary>
public partial class SessionWindow : ChromeWindow
{
    private readonly SessionViewModel? _session;
    private bool _returning;
    private bool _sessionEnded;
    private Action? _whenStopped;
    private Size _givenSize;

    /// <summary>For the XAML previewer only.</summary>
    public SessionWindow() => InitializeComponent();

    public SessionWindow(SessionViewModel session)
    {
        _session = session;
        DataContext = session;
        InitializeComponent();
        session.PropertyChanged += OnSessionChanged;
        Win32Properties.AddWndProcHookCallback(this, OnWindowMessage);
        NativeWindows.SetTransitions(this, enabled: false); // it is there at once, like the tab it was
        Opened += (_, _) => DispatcherTimer.RunOnce(() => NativeWindows.SetTransitions(this, enabled: true), TimeSpan.FromMilliseconds(400));

        // The keyboard goes into the session whenever this window becomes the active one.
        Activated += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (IsActive)
            {
                _session.FocusSession();
            }
        }, DispatcherPriority.Background);
    }

    public SessionViewModel? Session => _session;

    /// <summary>The pointer's position, while the user moves this window by its title bar.</summary>
    public event EventHandler<PixelPoint>? CarriedTo;

    public event EventHandler? Returned;

    /// <summary>This move has been away from the tabs, so going there means docking.</summary>
    public bool CanDock { get; set; }

    public void SizeFor(Size session)
    {
        _givenSize = session;
        Width = session.Width + Root.Margin.Left + Root.Margin.Right;
        Height = session.Height + Root.Margin.Top + Root.Margin.Bottom + Root.RowDefinitions[0].Height.Value;
    }

    /// <summary>Ends the user's move and then does <paramref name="next"/>, when Windows is done with it.</summary>
    public void StopMoving(Action next)
    {
        if (_whenStopped is null)
        {
            _whenStopped = next;
            NativeWindows.ReleaseMouse();
        }
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const uint moving = 0x0216, enterMove = 0x0231, exitMove = 0x0232;
        switch (message)
        {
            case enterMove:
                CanDock = false;
                break;
            case moving when _whenStopped is null && NativeWindows.Pointer is { } pointer:
                CarriedTo?.Invoke(this, pointer);
                break;
            case exitMove when _whenStopped is { } next:
                Dispatcher.UIThread.Post(() =>
                {
                    _whenStopped = null;
                    next();
                }, DispatcherPriority.Send);
                break;
        }

        return IntPtr.Zero;
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (_session is null)
        {
            return;
        }

        _session.PropertyChanged -= OnSessionChanged;
        if (!_returning && !_sessionEnded)
        {
            _session.Owner.CloseSessionCommand.Execute(_session); // closed by the user: like closing its tab
        }
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SessionViewModel.State) && _session?.State == SessionState.Closed)
        {
            _sessionEnded = true;
            Close();
        }
    }

    private void OnAttachClick(object? sender, RoutedEventArgs e) => ReturnToMainWindow();

    /// <summary>The session goes back into the main window, at this place among the tabs or as the last one, and this window closes.</summary>
    public void ReturnToMainWindow(int? index = null)
    {
        if (_session is null || _returning)
        {
            return;
        }

        // Let go of the session's window first, then the main window takes it: it is moved, not re-created, and stays
        // connected.
        _returning = true;
        var size = SessionContent.Bounds.Size;
        if (WindowState == WindowState.Normal && (Math.Abs(size.Width - _givenSize.Width) > 1 || Math.Abs(size.Height - _givenSize.Height) > 1))
        {
            _session.OwnWindowSize = size; // the user's choice; otherwise it opens at the size it has in the main window
        }

        NativeWindows.SetTransitions(this, enabled: false);
        SessionContent.DataContext = null;
        _session.Owner.AttachSession(_session, index);
        Returned?.Invoke(this, EventArgs.Empty); // the main window comes forward before this one goes, not another program
        Close();
    }
}
