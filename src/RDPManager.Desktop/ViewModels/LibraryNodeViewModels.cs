using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using RDPManager.Core.Connections;
using RDPManager.Core.Sessions;
using RDPManager.Desktop.Services;

namespace RDPManager.Desktop.ViewModels;

/// <summary>One row of the tree, which is shown as a flat, virtualised list (<see cref="MainViewModel.Rows"/>).</summary>
public abstract partial class LibraryNodeViewModel(MainViewModel owner) : ObservableObject
{
    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isRenaming;

    [ObservableProperty]
    private string _renameText = string.Empty;

    public MainViewModel Owner { get; } = owner;

    /// <summary>The row this one is shown under; null at the top level. Set by <see cref="PlaceChildren"/>.</summary>
    public LibraryNodeViewModel? Parent { get; private set; }

    public int Level { get; private set; }

    /// <summary>Nothing follows in the same parent: the connector line ends here.</summary>
    public bool IsLastChild { get; private set; }

    /// <summary>Gives everything below this node its place. Called when a branch has been built.</summary>
    internal void PlaceChildren()
    {
        var children = ChildNodes;
        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            (child.Parent, child.Level, child.IsLastChild) = (this, Level + 1, i == children.Count - 1);
            child.PlaceChildren();
        }
    }

    public abstract string Name { get; }

    /// <summary>The name of the row for screen readers.</summary>
    public sealed override string ToString() => Name;

    public abstract Guid Id { get; }

    public abstract string Glyph { get; }

    public string FilledGlyph => Icons.Filled(Glyph);

    public abstract IBrush? IconBrush { get; }

    public bool HasIconBrush => IconBrush is not null;

    public virtual bool IsContainer => false;

    public virtual bool HasChildren => false;

    public virtual IReadOnlyList<LibraryNodeViewModel> ChildNodes => [];

    public virtual string CountText => string.Empty;

    public virtual string ToolTip => Name;

    /// <summary>Re-reads theme-dependent values (icon colours) after a light/dark switch.</summary>
    public void RefreshTheme()
    {
        OnPropertyChanged(nameof(IconBrush));
        OnPropertyChanged(nameof(HasIconBrush));
    }

    partial void OnIsExpandedChanged(bool value) => Owner.OnNodeExpandedChanged(this);
}

public sealed partial class FolderNodeViewModel : LibraryNodeViewModel
{
    /// <summary>Replaced in place for small edits (rename, colour) so the tree is not rebuilt.</summary>
    [ObservableProperty]
    private Folder _folder;

    public FolderNodeViewModel(MainViewModel owner, Folder folder, bool isExpanded)
        : base(owner)
    {
        _folder = folder;
        IsExpanded = isExpanded;
    }

    public override Guid Id => Folder.Id;

    public List<LibraryNodeViewModel> Children { get; } = [];

    public override IReadOnlyList<LibraryNodeViewModel> ChildNodes => Children;

    public override string Name => Folder.Name;

    public override string Glyph => Icons.Folder;

    public override IBrush? IconBrush => Palette.BrushFor(Folder.Color);

    public override bool IsContainer => true;

    public override bool HasChildren => Children.Count > 0;

    public int ConnectionCount { get; set; }

    public override string CountText => ConnectionCount == 0 ? string.Empty : ConnectionCount.ToString(CultureInfo.CurrentCulture);

    partial void OnFolderChanged(Folder value)
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(ToolTip));
        RefreshTheme();
    }
}

/// <summary>The "Favourites" group at the top of the tree; its rows are copies of the favourite connections.</summary>
public sealed class FavoritesNodeViewModel : LibraryNodeViewModel
{
    public static readonly Guid FavoritesId = new("a1f0c3d2-0000-4000-8000-00000000f4f0");

    public FavoritesNodeViewModel(MainViewModel owner, bool isExpanded)
        : base(owner) => IsExpanded = isExpanded;

    public override Guid Id => FavoritesId;

    public override string Name => "Favourites";

    public override string Glyph => Icons.Star;

    public override IBrush? IconBrush => null; // yellow means "connecting"

    public override bool IsContainer => true;

    public List<ConnectionNodeViewModel> Children { get; } = [];

    public override IReadOnlyList<LibraryNodeViewModel> ChildNodes => Children;

    public override bool HasChildren => Children.Count > 0;

    public override string CountText => Children.Count.ToString(CultureInfo.CurrentCulture);
}

/// <summary>
/// "CyberArk" at the top of the tree, only with PSM: the accounts the user may use, by computer. Signed out, the row signs
/// in.
/// </summary>
public sealed class CyberArkNodeViewModel : LibraryNodeViewModel
{
    public static readonly Guid CyberArkId = new("a1f0c3d2-0000-4000-8000-0000000ca4c0");

    public CyberArkNodeViewModel(MainViewModel owner, bool isExpanded)
        : base(owner) => IsExpanded = isExpanded;

    public override Guid Id => CyberArkId;

    public override string Name => "CyberArk";

    public override string Glyph => Icons.Shield;

    public override IBrush? IconBrush => null;

    public override bool IsContainer => true;

    public List<ConnectionNodeViewModel> Children { get; } = [];

    public override IReadOnlyList<LibraryNodeViewModel> ChildNodes => Children;

    public override bool HasChildren => Children.Count > 0;

    /// <summary>"Sign in", "Signing in..."; null shows the number of servers.</summary>
    public string? Status { get; set; }

    public override string CountText => Status ?? Children.Count.ToString(CultureInfo.CurrentCulture);

    public string? SignedInUser { get; set; }

    public bool IsSignedIn => SignedInUser is not null;

    public override string ToolTip => SignedInUser is { } user
        ? $"CyberArk: {user}"
        : "CyberArk: not signed in";

    public void Refresh()
    {
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(ToolTip));
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(HasChildren));
    }

    /// <summary>A name-based id (the same name gives the same id every time).</summary>
    public static Guid StableId(string name)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name));
        return new Guid(hash.AsSpan(0, 16));
    }
}

public sealed partial class ConnectionNodeViewModel : LibraryNodeViewModel
{
    [ObservableProperty]
    private SessionState? _sessionState;

    /// <summary>Replaced in place for small edits (favourite, rename) so the tree is not rebuilt.</summary>
    [ObservableProperty]
    private ConnectionEntry _entry;

    public ConnectionNodeViewModel(MainViewModel owner, ConnectionEntry entry, string folderPath, SessionState? sessionState)
        : base(owner)
    {
        _entry = entry;
        FolderPath = folderPath;
        SessionState = sessionState;
    }

    public override Guid Id => Entry.Id;

    public string FolderPath { get; }

    public override string Name => Entry.Name;

    public override string Glyph => Icons.For(Entry.Icon);

    public override IBrush? IconBrush => Palette.BrushFor(Entry.IconColor);

    public string Address => Entry.DisplayAddress;

    /// <summary>The user name of a row under CyberArk, or the own way of a server that doesn't connect like the others.</summary>
    public string Detail => !IsLocal ? Entry.UserName is { } user && !Name.StartsWith(user, StringComparison.Ordinal) ? user : string.Empty
        : !Owner.CanUseCyberArkForServers ? string.Empty
        : Entry.Overrides.CyberArk switch
        {
            null => string.Empty,
            { IsUsed: false } => Owner.ServersUseCyberArk ? "directly" : string.Empty,
            var own => own.DisplayNameOn(Entry.Host),
        };

    public bool HasWays => IsLocal && Owner.CanUseCyberArkForServers;

    public IReadOnlyList<CyberArkOption> Ways => HasWays ? Owner.WaysTo(this) : [];

    public override string ToolTip
    {
        get
        {
            var user = Owner.CyberArkAccessOf(Entry) is { } access ? $"{access.DisplayNameOn(Entry.Host)} (CyberArk)" : Entry.UserName;
            return string.Join('\n', new[] { Entry.Name, Address, user }.Where(line => !string.IsNullOrEmpty(line)).Distinct());
        }
    }

    public bool IsFavorite => Entry.IsFavorite;

    /// <summary>A connection of the library (editable); false for a server under CyberArk.</summary>
    public bool IsLocal => Entry.Credential.Source != CredentialSource.ProviderManaged;

    public string FavoriteMenuText => Entry.IsFavorite ? "Remove from favourites" : "Add to favourites";

    public bool IsConnecting => SessionState is Core.Sessions.SessionState.Preparing or Core.Sessions.SessionState.Connecting or Core.Sessions.SessionState.Reconnecting;

    public bool IsConnected => SessionState == Core.Sessions.SessionState.Connected;

    public bool IsFailed => SessionState == Core.Sessions.SessionState.Failed;

    partial void OnSessionStateChanged(SessionState? value)
    {
        OnPropertyChanged(nameof(IsConnecting));
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(IsFailed));
    }

    partial void OnEntryChanged(ConnectionEntry value)
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Glyph));
        OnPropertyChanged(nameof(FilledGlyph));
        OnPropertyChanged(nameof(Address));
        OnPropertyChanged(nameof(ToolTip));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(Ways));
        OnPropertyChanged(nameof(IsFavorite));
        OnPropertyChanged(nameof(FavoriteMenuText));
        RefreshTheme();
    }
}

/// <summary>One search result: a connection, or "connect to the typed host".</summary>
public sealed class SearchResultViewModel
{
    private SearchResultViewModel(string title, string meta, string description, string glyph, IBrush? iconBrush, ConnectionNodeViewModel? node, string? host)
    {
        Title = title;
        Meta = meta;
        Description = description;
        Glyph = glyph;
        IconBrush = iconBrush;
        Node = node;
        Host = host;
    }

    public string Title { get; }

    public override string ToString() => Host is null ? Title : $"{Title}, {Meta}";

    /// <summary>The folder it is in, the user name under CyberArk, or the way a typed host is reached.</summary>
    public string Meta { get; }

    public string Description { get; }

    public string Glyph { get; }

    public string FilledGlyph => Icons.Filled(Glyph);

    public IBrush? IconBrush { get; }

    public bool HasIconBrush => IconBrush is not null;

    public ConnectionNodeViewModel? Node { get; }

    /// <summary>The typed host, when it isn't in the library.</summary>
    public string? Host { get; }

    /// <summary>Without CyberArk, although it is the default.</summary>
    public bool Directly { get; private init; }

    public bool IsConnection => Node is not null;

    public bool IsConnecting => Node?.IsConnecting ?? false;

    public bool IsConnected => Node?.IsConnected ?? false;

    public bool IsFailed => Node?.IsFailed ?? false;

    public static SearchResultViewModel ForHost(string host, string? cyberArkAccount) =>
        cyberArkAccount is null ? new(host, "Connect", host, Icons.Enter, null, null, host) : new(host, "CyberArk", $"{host}\n{cyberArkAccount} (CyberArk)", Icons.Enter, null, null, host);

    public static SearchResultViewModel ForHostDirectly(string host) =>
        new(host, "Direct", host, Icons.Enter, null, null, host) { Directly = true };

    public static SearchResultViewModel ForConnection(ConnectionNodeViewModel node) =>
        new(node.Name, !node.IsLocal ? node.Detail : node.FolderPath.Split(MainViewModel.PathSeparator)[^1].Trim(), string.IsNullOrEmpty(node.FolderPath) ? node.ToolTip : $"{node.ToolTip}\n{node.FolderPath}", node.Glyph, node.IconBrush, node, null);
}
