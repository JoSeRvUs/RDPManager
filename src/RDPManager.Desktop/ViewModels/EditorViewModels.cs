using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RDPManager.Core.Connections;

namespace RDPManager.Desktop.ViewModels;

public sealed record FolderOption(Guid? Id, string Path)
{
    public override string ToString() => Path;
}

public sealed partial class ConnectionEditorViewModel : ObservableObject
{
    private readonly ConnectionEntry? _original;
    private readonly LibraryData _library;
    private readonly ConnectionSettings _appDefaults;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _host = string.Empty;

    [ObservableProperty]
    private string _port = "3389";

    [ObservableProperty]
    private FolderOption? _selectedFolder;

    [ObservableProperty]
    private string _userName = string.Empty;

    [ObservableProperty]
    private string _domain = string.Empty;

    [ObservableProperty]
    private bool _isFavorite;

    [ObservableProperty]
    private string _tags = string.Empty;

    [ObservableProperty]
    private IconOption? _selectedIcon;

    [ObservableProperty]
    private ColorOption? _selectedIconColor;

    [ObservableProperty]
    private string? _error;

    public IReadOnlyList<IconOption> IconOptions { get; } = IconOption.All;

    public IReadOnlyList<ColorOption> ColorOptions { get; } = ColorOption.All;

    public ConnectionEditorViewModel(LibraryData library, ConnectionSettings appDefaults, ConnectionEntry? original, Guid? folderId)
    {
        _library = library;
        _appDefaults = appDefaults;
        _original = original;
        Title = original is null ? "New connection" : $"Connection properties  ·  {original.Name}";

        Folders = [new FolderOption(null, "(No folder)")];
        foreach (var option in Inheritance.FolderOptions(library, exclude: null))
        {
            Folders.Add(option);
        }

        var initialFolder = original?.FolderId ?? folderId;
        Name = original?.Name ?? string.Empty;
        Host = original?.Host ?? string.Empty;
        Port = (original?.Port ?? ConnectionEntry.DefaultRdpPort).ToString(CultureInfo.InvariantCulture);
        UserName = original?.UserName ?? string.Empty;
        Domain = original?.Domain ?? string.Empty;
        IsFavorite = original?.IsFavorite ?? false;
        Tags = string.Join(", ", original?.Tags ?? []);
        SelectedIcon = IconOption.All.FirstOrDefault(i => i.Icon == (original?.Icon ?? ConnectionIcon.Desktop)) ?? IconOption.All[0];
        SelectedIconColor = ColorOption.All.FirstOrDefault(c => string.Equals(c.Hex, original?.IconColor, StringComparison.OrdinalIgnoreCase))
            ?? ColorOption.All[0];
        Overrides = new SettingsOverridesViewModel(original?.Overrides ?? ConnectionSettings.Empty, Inheritance.Chain(library, initialFolder, appDefaults));
        SelectedFolder = Folders.FirstOrDefault(f => f.Id == initialFolder) ?? Folders[0];
    }

    public string Title { get; }

    public ObservableCollection<FolderOption> Folders { get; }

    public SettingsOverridesViewModel Overrides { get; }

    public ConnectionEntry? Result { get; private set; }

    partial void OnSelectedFolderChanged(FolderOption? value) =>
        Overrides?.SetInherited(Inheritance.Chain(_library, value?.Id, _appDefaults));

    /// <summary>Dialog section: 0 General, 1 Sign-in, 2 Display, 3 Devices, 4 Gateway, 5 Security.</summary>
    [ObservableProperty]
    private int _selectedSection;

    public bool TryComplete()
    {
        Error = Validate();
        if (Error is not null)
        {
            return false;
        }

        var host = Host.Trim();

        Result = new ConnectionEntry
        {
            Id = _original?.Id ?? Guid.NewGuid(),
            Name = string.IsNullOrWhiteSpace(Name) ? host : Name.Trim(),
            Host = host,
            Port = int.Parse(Port, CultureInfo.InvariantCulture),
            FolderId = SelectedFolder?.Id,
            UserName = string.IsNullOrWhiteSpace(UserName) ? null : UserName.Trim(),
            Domain = string.IsNullOrWhiteSpace(Domain) ? null : Domain.Trim(),
            IsFavorite = IsFavorite,
            Icon = SelectedIcon?.Icon ?? ConnectionIcon.Desktop,
            IconColor = SelectedIconColor?.Hex,
            Tags = Tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Credential = _original?.Credential ?? CredentialReference.AskUser,
            Overrides = Overrides.ToSettings(),
        };
        return true;
    }

    private string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Host))
        {
            return "Host required";
        }

        if (Host.Trim().Contains(' ', StringComparison.Ordinal))
        {
            return "Host: no spaces allowed";
        }

        if (!int.TryParse(Port, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
        {
            return "Port: 1 to 65535";
        }

        return Overrides.Validate();
    }
}

public sealed partial class FolderEditorViewModel : ObservableObject
{
    private readonly Folder? _original;
    private readonly LibraryData _library;
    private readonly ConnectionSettings _appDefaults;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private FolderOption? _selectedParent;

    [ObservableProperty]
    private ColorOption? _selectedColor;

    [ObservableProperty]
    private string? _error;

    public FolderEditorViewModel(LibraryData library, ConnectionSettings appDefaults, Folder? original, Guid? parentId)
    {
        _library = library;
        _appDefaults = appDefaults;
        _original = original;
        Title = original is null ? "New folder" : $"Folder properties  ·  {original.Name}";

        Parents = [new FolderOption(null, "(Top level)")];
        foreach (var option in Inheritance.FolderOptions(library, exclude: original?.Id))
        {
            Parents.Add(option);
        }

        var initialParent = original is null ? parentId : original.ParentId;
        Name = original?.Name ?? string.Empty;
        Overrides = new SettingsOverridesViewModel(original?.Overrides ?? ConnectionSettings.Empty, Inheritance.Chain(library, initialParent, appDefaults));
        SelectedParent = Parents.FirstOrDefault(p => p.Id == initialParent) ?? Parents[0];
        SelectedColor = ColorOption.All.FirstOrDefault(c => string.Equals(c.Hex, original?.Color, StringComparison.OrdinalIgnoreCase))
            ?? ColorOption.All[0];
    }

    public string Title { get; }

    public ObservableCollection<FolderOption> Parents { get; }

    public IReadOnlyList<ColorOption> Colors { get; } = ColorOption.All;

    public SettingsOverridesViewModel Overrides { get; }

    public Folder? Result { get; private set; }

    partial void OnSelectedParentChanged(FolderOption? value) =>
        Overrides?.SetInherited(Inheritance.Chain(_library, value?.Id, _appDefaults));

    /// <summary>Dialog section: 0 General, 1 Display, 2 Devices, 3 Gateway, 4 Security, 5 CyberArk.</summary>
    [ObservableProperty]
    private int _selectedSection;

    public bool TryComplete()
    {
        Error = string.IsNullOrWhiteSpace(Name) ? "Name required" : Overrides.Validate();
        if (Error is not null)
        {
            return false;
        }

        Result = new Folder
        {
            Id = _original?.Id ?? Guid.NewGuid(),
            Name = Name.Trim(),
            ParentId = SelectedParent?.Id,
            Color = SelectedColor?.Hex,
            Overrides = Overrides.ToSettings(),
        };
        return true;
    }
}

public sealed record ColorOption(string Name, string? Hex)
{
    public static IReadOnlyList<ColorOption> All { get; } =
        [new("No colour", null), .. Services.Palette.Colors.Select(c => new ColorOption(c.Name, c.Stored))];

    public Avalonia.Media.IBrush? Brush => Services.Palette.BrushFor(Hex);

    public bool IsDefault => Hex is null;

    public override string ToString() => Name;
}

public sealed record IconOption(ConnectionIcon Icon)
{
    public static IReadOnlyList<IconOption> All { get; } =
        Enum.GetValues<ConnectionIcon>().Select(i => new IconOption(i)).ToList();

    public string Glyph => Services.Icons.For(Icon);

    public string FilledGlyph => Services.Icons.Filled(Glyph);

    public string Name => Icon switch
    {
        ConnectionIcon.DesktopMac => "Workstation",
        ConnectionIcon.PlugConnected => "Plug",
        ConnectionIcon.CloudArchive => "Cloud archive",
        _ => Icon.ToString(),
    };

    public override string ToString() => Name;
}

public sealed partial class CredentialPromptViewModel : ObservableObject
{
    [ObservableProperty]
    private string _userName;

    [ObservableProperty]
    private string _domain;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private bool _rememberUserName = true;

    [ObservableProperty]
    private string? _error;

    public CredentialPromptViewModel(string connectionName, string address, string? userName, string? domain, string? notice, bool canRemember = true)
    {
        Title = $"Connect to {connectionName}";
        Address = address;
        Notice = notice;
        CanRemember = canRemember;
        _userName = userName ?? string.Empty;
        _domain = domain ?? string.Empty;
    }

    /// <summary>False for quick connections, which are not in the library. Only the user name is ever kept.</summary>
    public bool CanRemember { get; }

    public string Title { get; }

    public string Address { get; }

    public string? Notice { get; }

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public bool TryComplete()
    {
        Error = string.IsNullOrWhiteSpace(UserName) ? "User name required" : null;
        return Error is null;
    }
}

/// <summary>Folder lists and inheritance chains shared by the editors.</summary>
internal static class Inheritance
{
    /// <summary>Every folder as "Sites › Vienna (VIE) › Production", sorted by path; skips <paramref name="exclude"/> and its subfolders.</summary>
    public static IEnumerable<FolderOption> FolderOptions(LibraryData library, Guid? exclude) =>
        library.Folders
            .Where(f => exclude is not { } id || !library.IsSameOrDescendant(id, f.Id))
            .Select(f => new FolderOption(f.Id, PathOf(library, f.Id)))
            .OrderBy(o => o.Path, StringComparer.CurrentCultureIgnoreCase);

    public static string PathOf(LibraryData library, Guid? folderId) =>
        string.Join(MainViewModel.PathSeparator, library.GetFolderChain(folderId).Select(f => f.Name));

    /// <summary>Levels a value inside <paramref name="folderId"/> inherits from, nearest first, ending with the app defaults.</summary>
    public static IReadOnlyList<InheritanceLevel> Chain(LibraryData library, Guid? folderId, ConnectionSettings appDefaults)
    {
        var folders = library.GetFolderChain(folderId);
        var levels = new List<InheritanceLevel>(folders.Count + 1);
        for (var i = folders.Count - 1; i >= 0; i--)
        {
            levels.Add(new InheritanceLevel(string.Join(MainViewModel.PathSeparator, folders.Take(i + 1).Select(f => f.Name)), folders[i].Overrides));
        }

        levels.Add(new InheritanceLevel("app defaults", appDefaults));
        return levels;
    }
}
