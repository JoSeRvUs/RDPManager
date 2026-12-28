using Avalonia;
using RDPManager.Storage;
using Serilog;

namespace RDPManager.Desktop;

internal static class Program
{
    /// <summary>This process is the running RDPManager for its data folder; later starts are handed to it.</summary>
    internal static Services.SingleInstance? Instance { get; private set; }

    // STA is required: the RDP ActiveX control is an STA COM object.
    [STAThread]
    public static int Main(string[] args)
    {
#if !PRODUCTION
        Services.TestLibrary.Use();
#endif
        return Run(args);
    }

    private static int Run(string[] args)
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(AppDataPaths.Default.LogDirectory, "rdpmanager-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                fileSizeLimitBytes: 20 * 1024 * 1024,
                rollOnFileSizeLimit: true,
                formatProvider: System.Globalization.CultureInfo.InvariantCulture,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        try
        {
            var dataRoot = AppDataPaths.Default.DataRoot;
            Instance = Services.SingleInstance.TryAcquire(dataRoot);
            if (Instance is null && Services.SingleInstance.HandOver(dataRoot, RdpFileArgument(args)))
            {
                Log.Information("RDPManager is already running; handed this start over to it");
                return 0;
            }

            Log.Information("RDPManager {Version} starting on {OS}", ViewModels.MainViewModel.CurrentVersion, Environment.OSVersion.VersionString);
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Instance?.Dispose();
            Log.Information("RDPManager stopped");
            Log.CloseAndFlush();
        }
    }

    /// <summary>A .rdp file given on the command line (double-clicked in Explorer), if any.</summary>
    internal static string? RdpFileArgument(IReadOnlyList<string>? args) =>
        args?.FirstOrDefault(a => a.EndsWith(".rdp", StringComparison.OrdinalIgnoreCase));

    // Also used by the Avalonia XAML previewer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
