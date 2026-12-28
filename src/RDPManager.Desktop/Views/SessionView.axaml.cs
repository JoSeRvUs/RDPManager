using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Views;

/// <summary>A session: the engine's window, or the status page while it isn't signed in.</summary>
public partial class SessionView : UserControl
{
    /// <summary>Below this the status page leaves out what doesn't fit.</summary>
    private const double FullWidth = 340;
    private const double FullHeight = 240;

    /// <summary>The corners of "Border.card".</summary>
    private const double CornerRadiusOfCards = 6;

    /// <summary>Inside the 2 px edge of the active session, so both curves run in parallel.</summary>
    private const double CornerRadiusInsideEdge = 4;

    private (IntPtr Window, NativeRect Bounds, int Radius) _rounded;
    private bool _roundingQueued;
    private SessionViewModel? _session;

    public SessionView()
    {
        InitializeComponent();
        LayoutUpdated += (_, _) => QueueRounding();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Watch(DataContext as SessionViewModel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(DataContext as SessionViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Watch(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void Watch(SessionViewModel? session)
    {
        if (_session is not null)
        {
            _session.PropertyChanged -= OnSessionChanged;
        }

        _session = session;
        if (session is not null)
        {
            session.PropertyChanged += OnSessionChanged;
        }
    }

    /// <summary>Another active session: the edge moves without a new layout.</summary>
    private void OnSessionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SessionViewModel.IsSelected))
        {
            QueueRounding();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Decided before the content is measured, so a new size needs only one layout pass.
        Classes.Set("compact", availableSize.Width < FullWidth || availableSize.Height < FullHeight);
        return base.MeasureOverride(availableSize);
    }

    /// <summary>After the layout, when the engine's window has moved to its new place too.</summary>
    private void QueueRounding()
    {
        if (!_roundingQueued)
        {
            _roundingQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                _roundingQueued = false;
                RoundEngineWindow();
            }, DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// The engine's window covers whatever is drawn there, so the round corners have to be cut out of it (a window region).
    /// None in full screen.
    /// </summary>
    private void RoundEngineWindow()
    {
        if (DataContext is not SessionViewModel { EngineWindow: not 0 and var engine } session
            || TopLevel.GetTopLevel(this) is not { } top || top.TryGetPlatformHandle()?.Handle is not { } root)
        {
            return;
        }

        var window = engine; // the outermost window inside ours holds the engine's window and everything in it
        while (GetParent(window) is var parent && parent != root)
        {
            if (parent == IntPtr.Zero)
            {
                return;
            }

            window = parent;
        }

        if (!GetWindowRect(window, out var bounds))
        {
            return;
        }

        var (width, height) = (bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
        var size = new NativeRect { Right = width, Bottom = height };
        var radius = (int)Math.Round((session.HasEdge ? CornerRadiusInsideEdge : CornerRadiusOfCards) * top.RenderScaling);
        if (session.IsFillingTheScreen || Math.Min(width, height) < radius * 2) // it is a single point while connecting
        {
            radius = 0;
        }

        if (_rounded == (window, size, radius))
        {
            return;
        }

        _rounded = (window, size, radius);
        var region = radius == 0 ? IntPtr.Zero : CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);
        if (SetWindowRgn(window, region, redraw: true) == 0 && region != IntPtr.Zero)
        {
            _ = DeleteObject(region); // otherwise the region belongs to Windows now
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetParent(IntPtr hwnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr handle);
}
