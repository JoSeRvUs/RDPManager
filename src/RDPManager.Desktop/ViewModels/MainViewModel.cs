using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using RDPManager.Core.Connections;
using RDPManager.Core.Sessions;
using RDPManager.Desktop.Services;
using RDPManager.Storage;
using Serilog;

namespace RDPManager.Desktop.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public const string PathSeparator = " › ";

    private readonly JsonDocumentStore<LibraryData> _library;
    private readonly JsonDocumentStore<AppSettings> _settings;
    private readonly IDialogService _dialogs;
    private readonly AppDataPaths _paths;
    private readonly HashSet<Guid> _expandedFolders;
    private Dictionary<Guid, string> _folderPaths = [];
    private bool _building;
    private bool _patchingInPlace;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching), nameof(PanelTitle), nameof(PanelCountText))]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private SearchResultViewModel? _selectedSearchResult;

    [ObservableProperty]
    private LibraryNodeViewModel? _selectedNode;

    [ObservableProperty]
    private SessionViewModel? _selectedSession;

    [ObservableProperty]
    private bool _isLibraryVisible = true;

    public MainViewModel(
        JsonDocumentStore<LibraryData> library,
        JsonDocumentStore<AppSettings> settings,
        IDialogService dialogs,
        AppDataPaths paths,
        SessionServices? services = null)
    {
        _services = services ?? new SessionServices();
        _library = library;
        _settings = settings;
        _dialogs = dialogs;
        _paths = paths;
        _expandedFolders = [.. settings.Current.ExpandedFolders];
        _isSideBySide = settings.Current.SideBySide;
        _library.Changed += (_, _) => OnLibraryChanged();
        _library.SaveFailed += (_, ex) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Log.Error(ex, "Saving the library failed");
            _ = _dialogs.ShowMessageAsync("Changes not saved", ex.Message);
        });
        ThemeManager.Changed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(RefreshTheme);
        Sessions.CollectionChanged += (_, _) => OnSessionsChanged();
        Favorites = new FavoritesNodeViewModel(this, isExpanded: true);
        RebuildLibrary();
    }

    public ObservableCollection<LibraryNodeViewModel> RootNodes { get; } = [];

    public FavoritesNodeViewModel Favorites { get; }

    public RowCollection<LibraryNodeViewModel> Rows { get; } = new();

    public RowCollection<SearchResultViewModel> SearchResults { get; } = new();

    public ObservableCollection<SessionViewModel> Sessions { get; } = [];

    /// <summary>The sessions in the main window (tabs, or side by side), in tab order.</summary>
    public ObservableCollection<SessionViewModel> Tabs { get; } = [];

    /// <summary>
    /// The same sessions as <see cref="Tabs"/>, in the order they arrived: a tab that changes places must not move a
    /// session's window.
    /// </summary>
    public ObservableCollection<SessionViewModel> Docked { get; } = [];

    public bool IsMovingTab
    {
        get => _isMovingTab;
        private set => SetProperty(ref _isMovingTab, value);
    }

    private bool _isMovingTab;

    public bool HasSessions => Tabs.Count > 0;

    public bool ShowWelcome => !HasSessions;

    public string WelcomeTitle => Sessions.Count > 0 ? "All sessions in own windows" : "No open sessions";

    /// <summary>
    /// The view creates the session's own window in the same step, so the engine's window moves over without being
    /// re-created.
    /// </summary>
    public event EventHandler<SessionViewModel>? SessionDetached;

    public event EventHandler<SessionViewModel>? SessionShowRequested;

    public event EventHandler<SessionViewModel>? OwnWindowFullScreenRequested;

    public bool IsLibraryEmpty => _library.Current.Connections.Count == 0 && _library.Current.Folders.Count == 0;

    /// <summary>Everything the user can connect to: the library, and with PSM the accounts under CyberArk.</summary>
    public string LibraryCountText => (Library.Connections.Count + (CyberArkNode?.Children.Count ?? 0)).ToString(CultureInfo.CurrentCulture);

    public bool IsSearching => !string.IsNullOrWhiteSpace(SearchText);

    public string PanelTitle => IsSearching ? "Search results" : "Connections";

    /// <summary>No "0" above the rows for a typed host.</summary>
    public string PanelCountText => !IsSearching ? LibraryCountText
        : SearchResults.Count(r => r.IsConnection) is > 0 and var found ? found.ToString(CultureInfo.CurrentCulture) : string.Empty;

    public event EventHandler? SearchRequested;

    public bool ShowNoMatches => IsSearching && SearchResults.Count == 0;

    public string? StorageProblem => _library.LoadProblem ?? _settings.LoadProblem;

    public bool HasStorageProblem => StorageProblem is not null;

    public string Version { get; } = CurrentVersion;

    public static string CurrentVersion =>
        typeof(MainViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "dev";

    private LibraryData Library => _library.Current;

    private ConnectionSettings AppDefaults => _settings.Current.EffectiveDefaults;

    internal LibraryData LibrarySnapshot => Library;

    internal ConnectionSettings DefaultsSnapshot => AppDefaults;

    internal AppSettings SettingsSnapshot => _settings.Current;

    internal ConnectionNodeViewModel? FindConnectionNode(string name) =>
        Library.Connections.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) is { } entry
            ? new ConnectionNodeViewModel(this, entry, FolderPath(entry.FolderId), sessionState: null)
            : null;

    public async Task InitializeAsync()
    {
        if (HasStorageProblem)
        {
            await _dialogs.ShowMessageAsync(
                "Data not loaded",
                $"{StorageProblem}");
            return;
        }

        if (StartupFile is { } file)
        {
            await OpenRdpFileAsync(file);
        }
        else
        {
            ReopenTabs();
        }

        await StartUpdateChecksAsync();
    }

    /// <summary>The tabs of the last time come back, not connected: nothing is asked before the user connects one.</summary>
    private void ReopenTabs()
    {
        if (!_settings.Current.ReopenTabs || Sessions.Count > 0)
        {
            return;
        }

        foreach (var entry in _settings.Current.OpenTabs.Select(Library.FindConnection).OfType<ConnectionEntry>())
        {
            var session = new SessionViewModel(this, entry);
            Sessions.Add(session);
            session.MarkReopened();
        }

        SelectedSession = Tabs.FirstOrDefault();
    }

    private bool _tabsRecorded;

    /// <summary>Remembers which library connections have a tab, once, as the app closes.</summary>
    private void RecordOpenTabs()
    {
        if (_tabsRecorded)
        {
            return;
        }

        _tabsRecorded = true;
        var open = Tabs.Union(Sessions).Where(s => s.State != SessionState.Closed && Library.FindConnection(s.Entry.Id) is not null)
            .Select(s => s.Entry.Id).Distinct().ToList();
        if (!open.SequenceEqual(_settings.Current.OpenTabs))
        {
            SaveSettings(s => s with { OpenTabs = open });
        }
    }

    private bool EnsureWritable()
    {
        if (!_library.IsReadOnly)
        {
            return true;
        }

        _ = _dialogs.ShowMessageAsync("Library read-only", StorageProblem ?? "Data file unreadable");
        return false;
    }

    private bool TryUpdateLibrary(Func<LibraryData, LibraryData> change)
    {
        try
        {
            _library.Update(change);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Error(ex, "Saving the library failed");
            _ = _dialogs.ShowMessageAsync("Changes not saved", ex.Message);
            return false;
        }
    }
}
