using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Serilog;

namespace RDPManager.Desktop.Services;

/// <summary>
/// One RDPManager per Windows user and data folder, so two never write the same library. A second start hands its .rdp file
/// (or nothing) to the running one through a pipe only the same user can open.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const int MaxMessageLength = 4096;
    private readonly Mutex _mutex;
    private readonly string _name;
    private readonly CancellationTokenSource _stop = new();

    private SingleInstance(Mutex mutex, string name)
    {
        _mutex = mutex;
        _name = name;
    }

    /// <summary>The first instance for <paramref name="dataRoot"/>, or null when one is already running.</summary>
    public static SingleInstance? TryAcquire(string dataRoot)
    {
        var name = NameFor(dataRoot);
        var mutex = new Mutex(initiallyOwned: true, $@"Local\{name}", out var created);
        if (created)
        {
            return new SingleInstance(mutex, name);
        }

        mutex.Dispose();
        return null;
    }

    /// <summary>Hands <paramref name="file"/> (or null: just show the window) to the running instance.</summary>
    /// <returns>False when it did not answer (e.g. it is closing); then this start goes on by itself.</returns>
    public static bool HandOver(string dataRoot, string? file)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", NameFor(dataRoot), PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(2000);

            // Windows only lets the process the user just started bring a window to the front; pass that on.
            if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverProcess))
            {
                _ = AllowSetForegroundWindow(serverProcess);
            }

            var message = Encoding.UTF8.GetBytes((file is null ? string.Empty : Path.GetFullPath(file)) + "\n");
            pipe.Write(message);
            pipe.Flush();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Warning(ex, "The running RDPManager did not answer; starting another one");
            return false;
        }
    }

    public void Listen(Action<string?> onRequest) => _ = Task.Run(() => ListenAsync(onRequest, _stop.Token));

    private async Task ListenAsync(Action<string?> onRequest, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(stop);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                using var reader = new StreamReader(server, Encoding.UTF8);
                var line = await reader.ReadLineAsync(timeout.Token);
                onRequest(Parse(line));
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                // A start that connected and said nothing: ignore it.
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException ex)
            {
                Log.Warning(ex, "A later start could not be handed over");
            }
        }
    }

    /// <summary>A full path to a .rdp file, or null (just show the window) for anything else.</summary>
    internal static string? Parse(string? line) =>
        line is { Length: > 0 and <= MaxMessageLength } && Path.IsPathFullyQualified(line) &&
        line.EndsWith(".rdp", StringComparison.OrdinalIgnoreCase)
            ? line
            : null;

    /// <summary>The same for the same Windows user and data folder; different for tests that use their own folder.</summary>
    internal static string NameFor(string dataRoot)
    {
        var user = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        var key = $"{user}|{Path.GetFullPath(dataRoot).TrimEnd('\\').ToUpperInvariant()}";
        return "RDPManager-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24];
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Released on another thread than the one that took it: Windows frees it when the process ends.
        }

        _mutex.Dispose();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
