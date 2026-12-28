using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Views;

/// <summary>
/// A top-most window at the top edge of the full-screen area. The pointer is polled, because the session's native window
/// receives the mouse.
/// </summary>
public partial class FullScreenBar : Window
{
    private const uint OwnerWindow = 4;
    private static readonly TimeSpan HideDelay = TimeSpan.FromMilliseconds(900);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Window _owner;
    private PixelRect _area;
    private DateTime _lastInside;
    private DateTime _lastTick;
    private bool _shown;
    private bool _pinned;

    internal bool IsShownNow => _shown;

    public FullScreenBar()
        : this(new Window())
    {
    }

    public FullScreenBar(Window owner)
    {
        _owner = owner;
        InitializeComponent();
        _timer.Tick += OnTick;
        AddHandler(PointerReleasedEvent, (_, _) => Dispatcher.UIThread.Post(ReturnKeyboard, DispatcherPriority.Background), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    /// <summary>Starts tracking for the given full-screen area (in physical pixels); shows the bar briefly first.</summary>
    public void Attach(PixelRect area)
    {
        _area = area;
        Bar.Width = Math.Min(800, area.Width / RenderScaling);
        if (!IsVisible)
        {
            Show(_owner);
        }

        MonitorsButton.IsVisible = _owner.Screens.All.Count > 1;
        UpdateSwitchButtons();
        PlaceAtTop();
        _lastInside = DateTime.UtcNow + TimeSpan.FromSeconds(1.5); // visible for a moment so it can be discovered
        SetShown(true);
        _timer.Start();
    }

    public void Detach()
    {
        _timer.Stop();
        Pin(false);
        Hide();
        _shown = false;
    }

    private void PlaceAtTop()
    {
        var scaling = RenderScaling;
        var width = (int)Math.Round(Bounds.Width * scaling);
        Position = new PixelPoint(_area.X + ((_area.Width - Math.Max(width, 1)) / 2), _shown ? _area.Y : _area.Y - 2000);
    }

    private void SetShown(bool shown)
    {
        _shown = shown;
        PlaceAtTop();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        if (now - _lastTick >= TimeSpan.FromSeconds(1))
        {
            _lastTick = now;
            UpdateSwitchButtons();
        }

        if (!GetCursorPos(out var cursor))
        {
            return;
        }

        var scaling = RenderScaling;
        var barWidth = (int)Math.Round(Bounds.Width * scaling);
        var barHeight = (int)Math.Round(Bounds.Height * scaling);
        var left = _area.X + ((_area.Width - barWidth) / 2);
        var insideArea = cursor.X >= _area.X && cursor.X < _area.Right;
        var atTopEdge = insideArea && cursor.Y <= _area.Y + 1;
        var overBar = cursor.X >= left - 16 && cursor.X <= left + barWidth + 16 && cursor.Y >= _area.Y && cursor.Y <= _area.Y + barHeight + 16;

        if (!IsOwnerInFront())
        {
            // Another program is in front of the full-screen window: this top-most bar must not appear over it.
            if (_shown)
            {
                SetShown(false);
            }
        }
        else if (atTopEdge || (_shown && overBar) || _pinned)
        {
            if (now > _lastInside)
            {
                _lastInside = now;
            }

            if (!_shown)
            {
                SetShown(true);
            }
        }
        else if (_shown && now - _lastInside > HideDelay)
        {
            SetShown(false);
        }
    }

    /// <summary>The active window is the full-screen window or belongs to it (this bar, a dialog).</summary>
    private bool IsOwnerInFront()
    {
        if (_owner.TryGetPlatformHandle()?.Handle is not { } owner)
        {
            return true;
        }

        for (var window = GetForegroundWindow(); window != IntPtr.Zero; window = GetWindow(window, OwnerWindow))
        {
            if (window == owner)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A click made this bar the active window: the keyboard goes back into the session, unless the click opened something.</summary>
    private void ReturnKeyboard()
    {
        if (IsActive && _shown && _owner.WindowState != WindowState.Minimized)
        {
            _owner.Activate();
            if (ViewModel?.SelectedSession is { IsViewVisible: true } session)
            {
                session.FocusSession();
            }
        }
    }

    private void UpdateSwitchButtons() => SwitchButtons.IsVisible = ViewModel?.Tabs.Count(t => t.IsConnected) > 1;

    private void OnPin(object? sender, RoutedEventArgs e) => Pin(!_pinned);

    private void Pin(bool pinned)
    {
        _pinned = pinned;
        PinButton.Classes.Set("on", pinned);
    }

    private void OnMinimize(object? sender, RoutedEventArgs e) => _owner.WindowState = WindowState.Minimized;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
}
