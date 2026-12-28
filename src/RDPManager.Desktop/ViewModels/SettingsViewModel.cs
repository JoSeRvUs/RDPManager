using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RDPManager.Core.Connections;
using RDPManager.Storage;

namespace RDPManager.Desktop.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    public const int DefaultsSection = 1;
    public const int AboutSection = 5;

    [ObservableProperty]
    private AppTheme _theme;

    [ObservableProperty]
    private int _selectedSection;

    [ObservableProperty]
    private bool _reopenTabs;

    [ObservableProperty]
    private bool _checkForUpdates;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCyberArkForServers))]
    private bool _useCyberArk;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCyberArkForServers))]
    private int _cyberArkRouteIndex;

    [ObservableProperty]
    private string _updateStatus = string.Empty;

    [ObservableProperty]
    private string? _error;

    public SettingsViewModel(AppSettings settings, AppDataPaths paths, MainViewModel main)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(paths);
        Main = main;
        Theme = settings.Theme;
        ReopenTabs = settings.ReopenTabs;
        CheckForUpdates = settings.CheckForUpdates;
        _cyberArkWasOn = UseCyberArk = main.IsCyberArkEnabled;
        CyberArkRouteIndex = (int)(main.CyberArkPolicy.Route ?? settings.CyberArk.Route);
        CanChooseCyberArkRoute = main.CyberArkPolicy.Route is null;
        Defaults = new SettingsOverridesViewModel(settings.Defaults, [new InheritanceLevel("built-in", ConnectionSettings.SecureDefaults)], "Built-in");
        main.OfferCyberArkForServers(Defaults);
        DataFolder = paths.DataRoot;
        LogFolder = paths.LogDirectory;
        PinnedServers = [.. settings.PinnedServerIdentities.Select(p => new PinnedServer(p)).OrderBy(p => p.Host, StringComparer.CurrentCultureIgnoreCase)];
        PinnedServers.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasPinnedServers));
    }

    /// <summary>Computers the user accepted with "Don't ask again". Forgetting one applies after Save.</summary>
    public ObservableCollection<PinnedServer> PinnedServers { get; }

    public bool HasPinnedServers => PinnedServers.Count > 0;

    [RelayCommand]
    private async Task CheckUpdatesNowAsync()
    {
        UpdateStatus = "Checking...";
        UpdateStatus = await Main.CheckForUpdatesNowAsync();
    }

    [RelayCommand]
    private void ForgetServer(PinnedServer? server)
    {
        if (server is not null)
        {
            PinnedServers.Remove(server);
        }
    }

    public MainViewModel Main { get; }

    private readonly bool _cyberArkWasOn;

    public IReadOnlyList<string> CyberArkRoutes { get; } = ["Cloud gateway (SIA)", "PSM servers"];

    /// <summary>The user's own servers can go through the cloud gateway, not through PSM.</summary>
    public bool ShowsCyberArkForServers => UseCyberArk && CyberArkRouteIndex == (int)CyberArkRoute.InfrastructureAccess;

    public bool CanChooseCyberArkRoute { get; }

    public bool IsSystemTheme
    {
        get => Theme == AppTheme.System;
        set => SetTheme(value, AppTheme.System);
    }

    public bool IsDarkTheme
    {
        get => Theme == AppTheme.Dark;
        set => SetTheme(value, AppTheme.Dark);
    }

    public bool IsLightTheme
    {
        get => Theme == AppTheme.Light;
        set => SetTheme(value, AppTheme.Light);
    }

    public IReadOnlyList<ShortcutInfo> Shortcuts { get; } =
    [
        new("Ctrl+K", "Search or connect"),
        new("Ctrl+N", "New connection"),
        new("Ctrl+Shift+N", "New folder"),
        new("Enter / double-click", "Connect"),
        new("F2", "Rename"),
        new("Delete", "Delete"),
        new("← / →", "Collapse / expand folder"),
        new("Ctrl+W", "Close tab"),
        new("Ctrl+Tab", "Next tab"),
        new("F5", "Reconnect"),
        new("F11", "Full screen"),
        new("Ctrl+Alt+Break", "Leave full screen"),
        new("Ctrl+Alt+End", "Ctrl+Alt+Del in session"),
        new("Ctrl+B", "Side panel"),
        new("Ctrl+G", "Side by side"),
    ];

    public SettingsOverridesViewModel Defaults { get; }

    public string DataFolder { get; }

    public string LogFolder { get; }

    public string Version { get; } = MainViewModel.CurrentVersion;

    public IAsyncRelayCommand ImportLibraryCommand => Main.ImportLibraryCommand;

    public IAsyncRelayCommand ExportLibraryCommand => Main.ExportLibraryCommand;

    public IRelayCommand OpenDataFolderCommand => Main.OpenDataFolderCommand;

    public IRelayCommand OpenLogFolderCommand => Main.OpenLogFolderCommand;

    /// <summary>Puts what was edited here into the settings, once Save was accepted; null when the dialog was cancelled.</summary>
    public Func<AppSettings, AppSettings>? Result { get; private set; }

    private void SetTheme(bool selected, AppTheme theme)
    {
        if (selected)
        {
            Theme = theme;
        }
    }

    partial void OnThemeChanged(AppTheme value)
    {
        OnPropertyChanged(nameof(IsSystemTheme));
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsLightTheme));
    }

    public bool TryComplete()
    {
        Error = Defaults.Validate();
        if (Error is not null)
        {
            SelectedSection = DefaultsSection;
            return false;
        }

        var defaults = Defaults.ToSettings();
        List<string> pinned = [.. PinnedServers.Select(p => p.Pin)];
        Result = settings => settings with
        {
            Theme = Theme,
            ReopenTabs = ReopenTabs,
            CheckForUpdates = CheckForUpdates,
            // Untouched, it stays "on when there is a tenant" (IT may set one later).
            CyberArk = settings.CyberArk with
            {
                Enabled = UseCyberArk == _cyberArkWasOn ? settings.CyberArk.Enabled : UseCyberArk,
                Route = CanChooseCyberArkRoute ? (CyberArkRoute)CyberArkRouteIndex : settings.CyberArk.Route,
            },
            Defaults = defaults,
            PinnedServerIdentities = pinned,
        };
        return true;
    }
}

public sealed record ShortcutInfo(string Keys, string Action);

/// <param name="Pin">"host#SHA-256 thumbprint", as stored in the settings.</param>
public sealed record PinnedServer(string Pin)
{
    public string Host => Pin.Split('#')[0];

    public string Thumbprint => Pin.Contains('#', StringComparison.Ordinal) ? Pin[(Pin.IndexOf('#', StringComparison.Ordinal) + 1)..] : string.Empty;

    public string? ShortThumbprint => SessionSecurity.Shorten(Thumbprint);
}
