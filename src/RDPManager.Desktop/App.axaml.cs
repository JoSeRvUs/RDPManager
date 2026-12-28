using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using RDPManager.Core.Connections;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.Services;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using RDPManager.Storage;
using Serilog;

namespace RDPManager.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        DesignTokens.Install(Resources);
        AccessibleNames.Install();
        ThemeManager.Initialize(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log.Error(e.Exception, "Unhandled UI exception");
            e.Handled = true;
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = AppDataPaths.Default;
            // Both files are encrypted for this Windows user; plain files of older versions are encrypted on first start.
            var library = new JsonDocumentStore<LibraryData>(paths.LibraryFile, paths.BackupDirectory, LibraryData.Empty, LibraryMigration.Format);
            var settings = new JsonDocumentStore<AppSettings>(paths.SettingsFile, paths.BackupDirectory, new AppSettings(), StorageJson.Encrypted);
            library.Load();
            settings.Load();
            ThemeManager.Apply(settings.Current.Theme);

            var window = new MainWindow();
            IDialogService dialogs = new DialogService(window);
            var updates = UpdateCheck.ConfiguredRepository is { } repository ? new UpdateCheck(repository) : null;
#if !PRODUCTION
            if (TestLibrary.IsActive)
            {
                window.Title += " (test library)";
            }

            if (DiagnosticHooks.StartOffScreen)
            {
                DiagnosticHooks.PlaceOffScreen(window);
            }

            if (E2EScenario.IsEnabled)
            {
                dialogs = new ScenarioDialogs(dialogs, Environment.GetEnvironmentVariable(DiagnosticHooks.SnapshotVariable) ?? paths.LogDirectory);
                updates = null;
            }
#endif

            var viewModel = new MainViewModel(library, settings, dialogs, paths)
            {
                StartupFile = Program.RdpFileArgument(desktop.Args),
                CyberArkPolicy = CyberArkPolicy.Read(),
                Updates = updates,
                UpdateInstaller = UpdateInstaller.IsInstalled ? new UpdateInstaller(paths.UpdateDirectory) : null,
            };
            window.DataContext = viewModel;
            desktop.MainWindow = window;

            // A later start (Start menu, a double-clicked .rdp file) shows this window instead of opening another.
            Program.Instance?.Listen(file => Dispatcher.UIThread.Post(() =>
            {
                window.ShowFromElsewhere();
                if (file is not null)
                {
                    _ = viewModel.OpenRdpFileAsync(file);
                }
            }));
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
