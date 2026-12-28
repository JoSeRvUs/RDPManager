using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Views;

/// <summary>
/// Side by side, a click into a session goes to the engine's window, which the app never sees. A mouse hook on those threads
/// (never system-wide) passes the position on, and the session under it becomes the selected one.
/// </summary>
public partial class MainWindow
{
    private const int WhMouse = 7;
    private const int HcAction = 0;
    private const long WmLeftButtonDown = 0x0201;
    private const long WmRightButtonDown = 0x0204;
    private const long WmMiddleButtonDown = 0x0207;
    private const uint GetAncestorRoot = 2;

    private readonly List<IntPtr> _mouseHooks = [];
    private readonly HashSet<SessionViewModel> _watchedSessions = [];
    private HookProc? _mouseCallback; // kept here: Windows calls it for as long as the hooks live
    private IntPtr _hookedWindow;

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr data);

    /// <summary>Hooks the threads of the windows inside this one while side by side; none otherwise.</summary>
    private void UpdateSessionClickTracking()
    {
        UnhookSessionThreads();
        if (_viewModel is not { IsGridShown: true } || TryGetPlatformHandle()?.Handle is not { } window)
        {
            return;
        }

        _mouseCallback ??= OnMouseMessage;
        _hookedWindow = window;
        var threads = new HashSet<uint>();
        _ = EnumChildWindows(window, (child, data) =>
        {
            threads.Add(GetWindowThreadProcessId(child, out _));
            return true;
        }, IntPtr.Zero);
        foreach (var thread in threads)
        {
            var hook = SetWindowsHookEx(WhMouse, _mouseCallback, IntPtr.Zero, thread);
            if (hook != IntPtr.Zero)
            {
                _mouseHooks.Add(hook);
            }
        }
    }

    private void UnhookSessionThreads()
    {
        foreach (var hook in _mouseHooks)
        {
            _ = UnhookWindowsHookEx(hook);
        }

        _mouseHooks.Clear();
    }

    /// <summary>A session's window appears when it connects: its thread is hooked then.</summary>
    private void WatchSessions()
    {
        if (_viewModel is null)
        {
            return;
        }

        foreach (var gone in _watchedSessions.Except(_viewModel.Sessions).ToList())
        {
            gone.PropertyChanged -= OnWatchedSessionChanged;
            _watchedSessions.Remove(gone);
        }

        foreach (var session in _viewModel.Sessions.Where(_watchedSessions.Add))
        {
            session.PropertyChanged += OnWatchedSessionChanged;
        }
    }

    private void OnWatchedSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SessionViewModel.IsViewVisible) && _viewModel is { IsGridShown: true })
        {
            Dispatcher.UIThread.Post(UpdateSessionClickTracking, DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// The keyboard goes into the selected session, or back to the app's window when that session is not live, so typing
    /// never goes to the one next to it.
    /// </summary>
    private void FocusSelectedSession()
    {
        // Giving a session the keyboard brings its window to the front, over the session window the user just opened.
        if (!IsActive || _viewModel?.SelectedSession is not { } session)
        {
            return;
        }

        if (session.IsViewVisible)
        {
            session.FocusSession();
        }
        else if (_viewModel.IsGridShown && TryGetPlatformHandle()?.Handle is { } window)
        {
            _ = SetFocus(window);
        }
    }

    /// <summary>A click on a session's status page (the app's own content) selects that session.</summary>
    private void OnSessionCellPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: SessionViewModel session } && _viewModel is { } viewModel && viewModel.SelectedSession != session)
        {
            viewModel.SelectedSession = session;
        }
    }

    // Called on the thread that owns the clicked window: only the position is passed on to the UI thread.
    private IntPtr OnMouseMessage(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code == HcAction && wParam.ToInt64() is WmLeftButtonDown or WmRightButtonDown or WmMiddleButtonDown)
        {
            // The engine's thread may also serve sessions in their own windows: only clicks inside this window count.
            var info = Marshal.PtrToStructure<MouseHookStruct>(lParam);
            if (GetAncestor(info.Hwnd, GetAncestorRoot) == _hookedWindow)
            {
                var point = info.Point;
                Dispatcher.UIThread.Post(() => SelectSessionAt(new PixelPoint(point.X, point.Y)));
            }
        }

        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private void SelectSessionAt(PixelPoint screen)
    {
        if (_viewModel is not { IsGridShown: true } viewModel)
        {
            return;
        }

        foreach (var session in viewModel.Tabs)
        {
            if (session != viewModel.SelectedSession && session.HostView is { IsEffectivelyVisible: true } view &&
                new PixelRect(view.PointToScreen(default), PixelSize.FromSize(view.Bounds.Size, RenderScaling)).Contains(screen))
            {
                viewModel.SelectedSession = session;
                return;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseHookStruct
    {
        public NativePoint Point;
        public IntPtr Hwnd;
        public uint HitTestCode;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr SetWindowsHookEx(int hookType, HookProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr data);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr SetFocus(IntPtr hwnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
}
