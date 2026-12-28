using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using RDPManager.Core.Sessions;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using RDPManager.Storage;
using Serilog;

namespace RDPManager.Desktop.Services;

/// <summary>Developer hooks. Each one is off unless its environment variable is set.</summary>
internal static class DiagnosticHooks
{
    public const string SnapshotVariable = "RDPMANAGER_SNAPSHOT_DIR";

    public const string AutoConnectVariable = "RDPMANAGER_AUTOCONNECT";

    public const string ExitAfterVariable = "RDPMANAGER_EXIT_AFTER_SECONDS";

    public const string StartOffScreenVariable = "RDPMANAGER_START_OFFSCREEN";

    /// <summary>Far outside every monitor: the window is "visible" to Windows (so ActiveX activates) but not to the user.</summary>
    public static readonly PixelPoint OffScreen = new(-30000, -30000);

    public static bool StartOffScreen => Environment.GetEnvironmentVariable(StartOffScreenVariable) == "1";

    public static void PlaceOffScreen(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = OffScreen;
    }

    public static async Task RunAsync(MainWindow window, MainViewModel viewModel)
    {
        var snapshotDir = Environment.GetEnvironmentVariable(SnapshotVariable);
        var autoConnect = Environment.GetEnvironmentVariable(AutoConnectVariable);
        var exitAfter = int.TryParse(Environment.GetEnvironmentVariable(ExitAfterVariable), out var seconds) ? seconds : 0;
        if (E2EScenario.IsEnabled)
        {
            await Task.Delay(1500);
            await E2EScenario.RunAsync(window, viewModel, snapshotDir ?? Path.GetTempPath());
            window.Close(); // as the user does it: with open sessions the app asks first
            await Task.Delay(500);
            window.OwnedWindows.OfType<MessageWindow>().FirstOrDefault()?.Close(true);
            return;
        }

        if (string.IsNullOrEmpty(snapshotDir) && string.IsNullOrEmpty(autoConnect) && exitAfter == 0)
        {
            return;
        }

        Log.Information("Diagnostic hooks active: snapshots={Snapshots} autoconnect={AutoConnect} exitAfter={ExitAfter}", snapshotDir, autoConnect, exitAfter);
        await Task.Delay(1500);
        Snapshot(window, snapshotDir, "01-main");

        if (!string.IsNullOrEmpty(snapshotDir))
        {
            await SnapshotDialogsAsync(window, viewModel, snapshotDir);
            viewModel.IsLibraryVisible = false;
            await Task.Delay(400);
            Snapshot(window, snapshotDir, "05-panel-hidden");
            viewModel.IsLibraryVisible = true;

            viewModel.SearchText = "vie-sql";
            await Task.Delay(400);
            Snapshot(window, snapshotDir, "06-search");
            viewModel.ClearSearchCommand.Execute(null);
        }

        if (!string.IsNullOrEmpty(autoConnect))
        {
            var node = viewModel.FindConnectionNode(autoConnect);
            if (node is null)
            {
                Log.Warning("Diagnostic autoconnect: no connection named {Name}", autoConnect);
            }
            else
            {
                var task = viewModel.ConnectCommand.ExecuteAsync(node);
                var lastState = (SessionState?)null;
                var deadline = DateTime.UtcNow.AddSeconds(60);
                while (DateTime.UtcNow < deadline)
                {
                    await Task.Delay(500);
                    var state = viewModel.SelectedSession?.State;
                    if (window.FindControl<ListBox>("SessionTabs") is { } tabs)
                    {
                        Log.Information("Diagnostic: tab strip containers={Count} bounds={Bounds}", tabs.GetRealizedContainers().Count(), tabs.Bounds);
                    }

                    if (state != lastState)
                    {
                        Log.Information("Diagnostic autoconnect: state {State} ({Status} {Error})", state, viewModel.SelectedSession?.StatusText, viewModel.SelectedSession?.ErrorText);
                        Snapshot(window, snapshotDir, $"06-session-{state}");
                        lastState = state;
                    }

                    if (state is SessionState.Failed or SessionState.Disconnected)
                    {
                        break;
                    }
                }

                await task;
            }
        }

        if (exitAfter > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(exitAfter));
            Log.Information("Diagnostic hooks: closing");
            viewModel.CloseAllSessions();
            window.Close();
        }
    }

    private static async Task SnapshotDialogsAsync(Window owner, MainViewModel viewModel, string directory)
    {
        var library = viewModel.LibrarySnapshot;
        var defaults = viewModel.DefaultsSnapshot;
        var entry = library.Connections.Count > 0 ? library.Connections[0] : null;
        var folder = library.Folders.Count > 0 ? library.Folders[^1] : null;

        await ShowAndSnapshotAsync(new ConnectionEditorWindow { DataContext = new ConnectionEditorViewModel(library, defaults, entry, null) }, directory, "02-connection-editor");
        await ShowAndSnapshotAsync(
            new ConnectionEditorWindow { DataContext = new ConnectionEditorViewModel(library, defaults, entry, null) { SelectedSection = 1 } },
            directory,
            "02b-connection-editor-sign-in");
        await ShowAndSnapshotAsync(
            new ConnectionEditorWindow { DataContext = new ConnectionEditorViewModel(library, defaults, entry, null) { SelectedSection = 2 } },
            directory,
            "02c-connection-editor-display");
        await ShowAndSnapshotAsync(
            new ConnectionEditorWindow { DataContext = new ConnectionEditorViewModel(library, defaults, entry, null) { SelectedSection = 3 } },
            directory,
            "03-connection-editor-devices");
        await ShowAndSnapshotAsync(
            new SettingsWindow { DataContext = new SettingsViewModel(viewModel.SettingsSnapshot, AppDataPaths.Default, viewModel) },
            directory,
            "04c-settings");
        await ShowAndSnapshotAsync(
            new SettingsWindow { DataContext = new SettingsViewModel(viewModel.SettingsSnapshot, AppDataPaths.Default, viewModel) { SelectedSection = SettingsViewModel.AboutSection } },
            directory,
            "04e-settings-about");
        await ShowAndSnapshotAsync(new FolderEditorWindow { DataContext = new FolderEditorViewModel(library, defaults, folder, null) }, directory, "04-folder-editor");
        await ShowAndSnapshotAsync(
            new CredentialPromptWindow { DataContext = new CredentialPromptViewModel("DC01", "dc01.contoso.com", "admin", "CORP", null) },
            directory,
            "04b-credential-prompt");
        var unknown = new RDPManager.Rdp.ServerIdentityResult { Answered = true, Thumbprint = new string('A', 64), Problems = ["The certificate is not from a trusted certifying authority."] };
        await ShowAndSnapshotAsync(new ServerIdentityWindow { DataContext = new ServerIdentityViewModel("DC01", "dc01.contoso.com", unknown) }, directory, "04d-identity");
        _ = owner;
    }

    private static async Task ShowAndSnapshotAsync(Window dialog, string directory, string name)
    {
        PlaceOffScreen(dialog);
        dialog.Show();
        await Task.Delay(800);
        Snapshot(dialog, directory, name);
        dialog.Close();
    }

    private static void Snapshot(TopLevel window, string? directory, string name)
    {
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(directory);
            var scaling = window.RenderScaling;
            var size = new PixelSize((int)(window.Bounds.Width * scaling), (int)(window.Bounds.Height * scaling));
            using var bitmap = new RenderTargetBitmap(size, new Vector(96 * scaling, 96 * scaling));
            bitmap.Render(window);
#pragma warning disable CS0618 // PNG is the default encoder; the options overload adds nothing here.
            bitmap.Save(Path.Combine(directory, name + ".png"));
#pragma warning restore CS0618
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
        {
            Log.Warning(ex, "Snapshot {Name} failed", name);
        }
    }

}
