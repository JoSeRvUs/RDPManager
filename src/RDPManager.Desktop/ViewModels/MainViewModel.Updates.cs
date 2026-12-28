using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RDPManager.Desktop.Services;
using Serilog;

namespace RDPManager.Desktop.ViewModels;

// A newer version: found on GitHub, downloaded and installed with two clicks.
public sealed partial class MainViewModel
{
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromDays(1);

    /// <summary>The verified setup of <see cref="AvailableUpdate"/>, once downloaded.</summary>
    private string? _updateSetup;
    private Avalonia.Threading.DispatcherTimer? _updateTimer;

    /// <summary>Looks for new releases; null when the build names no repository.</summary>
    internal UpdateCheck? Updates { get; init; }

    /// <summary>Installs them; null for the unzipped app, which only gets a link.</summary>
    internal UpdateInstaller? UpdateInstaller { get; init; }

    public bool CanCheckForUpdates => Updates is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(UpdateTitle), nameof(UpdateActionText))]
    private UpdateInfo? _availableUpdate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateText), nameof(IsUpdateStarted))]
    private bool _isDownloadingUpdate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateText))]
    private int _updateProgress;

    [ObservableProperty]
    private string? _updateError;

    public bool HasUpdate => AvailableUpdate is not null;

    public bool IsUpdateReady => _updateSetup is not null;

    public bool IsUpdateStarted => IsDownloadingUpdate || IsUpdateReady;

    private bool CanInstall => UpdateInstaller is not null && AvailableUpdate?.Package is not null;

    public string UpdateTitle => AvailableUpdate is { } update ? $"RDPManager {update.Version}" : string.Empty;

    public string UpdateText => IsDownloadingUpdate ? $"Downloading  ·  {UpdateProgress} %" : IsUpdateReady ? "Ready to install" : $"Installed: {CurrentVersion}";

    public string UpdateActionText => IsUpdateReady ? "Restart" : CanInstall ? "Update" : "Download";

    /// <summary>The setup is running and waits for the app: close without asking again.</summary>
    public event EventHandler? CloseForUpdateRequested;

    private async Task StartUpdateChecksAsync()
    {
        if (Updates is null)
        {
            return;
        }

        UpdateInstaller?.CleanUp(CurrentVersion);

        // The app often stays open for days.
        _updateTimer = new Avalonia.Threading.DispatcherTimer(TimeSpan.FromHours(1), Avalonia.Threading.DispatcherPriority.Background, (_, _) => _ = CheckForUpdatesInBackgroundAsync());
        _updateTimer.Start();
        await CheckForUpdatesInBackgroundAsync();
    }

    private async Task CheckForUpdatesInBackgroundAsync()
    {
        var settings = _settings.Current;
        if (!settings.CheckForUpdates || HasUpdate
            || (settings.LastUpdateCheck is { } last && DateTimeOffset.Now - last < UpdateInterval))
        {
            return;
        }

        await CheckForUpdatesNowAsync();
    }

    internal async Task<string> CheckForUpdatesNowAsync()
    {
        if (Updates is null)
        {
            return "No update source";
        }

        if (IsUpdateStarted)
        {
            return string.Empty; // shown already
        }

        try
        {
            AvailableUpdate = await Updates.FindNewerAsync(CurrentVersion);
            UpdateError = null;
            if (AvailableUpdate is null)
            {
                // Only then is it done for today: a waiting update is offered again at the next start.
                SaveSettings(s => s with { LastUpdateCheck = DateTimeOffset.Now });
            }

            Log.Information("Update check: {Result}", AvailableUpdate?.Version ?? "up to date");
            return AvailableUpdate is null ? "Up to date" : string.Empty;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            Log.Warning("Update check failed: {Message}", ex.Message);
            return "GitHub unreachable";
        }
    }

    /// <summary>The one button of an update: download it, then restart into it. Without our setup: open its page.</summary>
    [RelayCommand(IncludeCancelCommand = true)]
    private async Task RunUpdateAsync(CancellationToken cancellation)
    {
        if (AvailableUpdate is not { } update)
        {
            return;
        }

        if (!CanInstall)
        {
            _dialogs.OpenLink(update.Page);
        }
        else if (_updateSetup is { } setup)
        {
            await RestartIntoUpdateAsync(update, setup);
        }
        else
        {
            await DownloadUpdateAsync(update, cancellation);
        }
    }

    private async Task DownloadUpdateAsync(UpdateInfo update, CancellationToken cancellation)
    {
        UpdateError = null;
        UpdateProgress = 0;
        IsDownloadingUpdate = true;
        try
        {
            SetUpdateSetup(await UpdateInstaller!.DownloadAsync(update, new Progress<int>(p => UpdateProgress = p), cancellation));
            Log.Information("Update {Version} downloaded", update.Version);
        }
        catch (OperationCanceledException)
        {
            Log.Information("Update download cancelled");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Warning("Update download failed: {Message}", ex.Message);
            UpdateError = ex is InvalidDataException ? "Checksum mismatch" : "Download failed";
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

    private async Task RestartIntoUpdateAsync(UpdateInfo update, string setup)
    {
        if (ActiveSessionCount is > 0 and var open
            && !await _dialogs.ConfirmAsync("Restart RDPManager", $"Open sessions: {open}", "Disconnect and restart"))
        {
            return;
        }

        try
        {
            UpdateInstaller!.Start(setup, update.Package!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            Log.Error(ex, "Starting the update failed");
            UpdateError = "Update not started";
            SetUpdateSetup(null); // downloaded again
            return;
        }

        Log.Information("Update {Version} started, closing", update.Version);
        CloseForUpdateRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SetUpdateSetup(string? file)
    {
        _updateSetup = file;
        OnPropertyChanged(nameof(UpdateText));
        OnPropertyChanged(nameof(UpdateActionText));
        OnPropertyChanged(nameof(IsUpdateReady));
        OnPropertyChanged(nameof(IsUpdateStarted));
    }

    [RelayCommand]
    private void OpenUpdatePage()
    {
        if (AvailableUpdate is { } update)
        {
            _dialogs.OpenLink(update.Page);
        }
    }
}
