using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace RDPManager.Desktop.Services;

/// <summary>What Avalonia doesn't offer for dragging windows onto each other. Does nothing without a real window (tests).</summary>
internal static class NativeWindows
{
    private const uint NextWindow = 2;
    private const uint AncestorRoot = 2;
    private const int ExtendedStyle = -20;
    private const long TransparentToMouse = 0x20;
    private const int TransitionsForceDisabled = 3;
    private const int Cloaked = 14;
    private const int LeftButton = 1;

    public static bool IsLeftButtonDown => GetKeyState(LeftButton) < 0;

    public static PixelPoint? Pointer => GetCursorPos(out var point) ? new PixelPoint(point.X, point.Y) : null;

    /// <summary>All mouse input goes to this window until the button is released.</summary>
    public static void TakeMouse(Window window)
    {
        if (Handle(window) is var hwnd && hwnd != 0)
        {
            _ = SetCapture(hwnd);
        }
    }

    /// <summary>Also ends a move that Windows is carrying out.</summary>
    public static void ReleaseMouse() => _ = ReleaseCapture();

    /// <summary>Windows' own fade and zoom when a window opens or closes; off, a tab becomes a window without a pause.</summary>
    public static void SetTransitions(Window window, bool enabled)
    {
        if (Handle(window) is var hwnd && hwnd != 0)
        {
            var disabled = enabled ? 0 : 1;
            _ = DwmSetWindowAttribute(hwnd, TransitionsForceDisabled, ref disabled, sizeof(int));
        }
    }

    /// <summary>Is <paramref name="window"/> what the user sees at this point of the screen, apart from the window they are carrying?</summary>
    public static bool IsInFront(Window window, PixelPoint point, Window? except)
    {
        var (target, carried) = (Handle(window), except is null ? 0 : Handle(except));
        if (target == 0)
        {
            return true;
        }

        for (var hwnd = GetTopWindow(0); hwnd != 0; hwnd = GetWindow(hwnd, NextWindow))
        {
            if (hwnd == target)
            {
                return true;
            }

            if (hwnd != carried && IsWindowVisible(hwnd) && !IsIconic(hwnd) && GetWindowRect(hwnd, out var rect) &&
                point.X >= rect.Left && point.X < rect.Right && point.Y >= rect.Top && point.Y < rect.Bottom &&
                (GetWindowLongPtr(hwnd, ExtendedStyle) & TransparentToMouse) == 0 && !IsCloaked(hwnd))
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsCloaked(nint hwnd) => DwmGetWindowAttribute(hwnd, Cloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static nint Handle(Window window) => window.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } handle ? GetAncestor(handle.Handle, AncestorRoot) : 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern short GetKeyState(int key);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SetCapture(nint hwnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetTopWindow(nint hwnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetWindow(nint hwnd, uint command);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetAncestor(nint hwnd, uint flags);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetWindowLongPtr(nint hwnd, int index);

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
}
