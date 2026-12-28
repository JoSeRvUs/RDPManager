using System.Runtime.InteropServices;

namespace RDPManager.Rdp;

/// <summary>Finds and closes the Windows dialogs of this process (class "#32770"); the app's own windows are of another class.</summary>
internal static unsafe class WarningDialog
{
    private const uint WmClose = 0x0010;

    public static List<nint> Open()
    {
        var found = new List<nint>();
        var handle = GCHandle.Alloc(found);
        try
        {
            _ = EnumWindows(&Collect, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return found;
    }

    public static void Dismiss(nint dialog) => _ = PostMessageW(dialog, WmClose, 0, 0);

    [UnmanagedCallersOnly]
    private static int Collect(nint window, nint state)
    {
        const int length = 8;
        var name = stackalloc char[length];
        _ = GetWindowThreadProcessId(window, out var process);
        if (process == Environment.ProcessId && IsWindowVisible(window) != 0
            && new ReadOnlySpan<char>(name, GetClassNameW(window, name, length)).SequenceEqual("#32770"))
        {
            ((List<nint>)GCHandle.FromIntPtr(state).Target!).Add(window);
        }

        return 1;
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint state);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(nint window, out int process);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int IsWindowVisible(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetClassNameW(nint window, char* name, int length);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int PostMessageW(nint window, uint message, nint w, nint l);
}
