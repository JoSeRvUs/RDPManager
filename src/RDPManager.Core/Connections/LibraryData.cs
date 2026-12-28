namespace RDPManager.Core.Connections;

public sealed record LibraryData
{
    /// <summary>2: saved passwords removed (version 1 referred to Windows Credential Manager entries).</summary>
    public const int CurrentSchemaVersion = 2;

    public static LibraryData Empty { get; } = new();

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public IReadOnlyList<Folder> Folders { get; init; } = [];
    public IReadOnlyList<ConnectionEntry> Connections { get; init; } = [];

    public Folder? FindFolder(Guid? id) => id is null ? null : Folders.FirstOrDefault(f => f.Id == id);

    public ConnectionEntry? FindConnection(Guid id) => Connections.FirstOrDefault(c => c.Id == id);

    /// <summary>Folders from the root down to (and including) <paramref name="folderId"/>. Robust against cycles.</summary>
    public IReadOnlyList<Folder> GetFolderChain(Guid? folderId)
    {
        var chain = new List<Folder>();
        var seen = new HashSet<Guid>();
        var current = FindFolder(folderId);
        while (current is not null && seen.Add(current.Id))
        {
            chain.Add(current);
            current = FindFolder(current.ParentId);
        }

        chain.Reverse();
        return chain;
    }

    public string GetFolderPath(Guid? folderId) => string.Join(" / ", GetFolderChain(folderId).Select(f => f.Name));

    public bool IsSameOrDescendant(Guid folderId, Guid? candidateDescendant) =>
        GetFolderChain(candidateDescendant).Any(f => f.Id == folderId);

    public ConnectionSettings ResolveSettings(ConnectionEntry entry, ConnectionSettings appDefaults)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Overrides.InheritFrom(ResolveFolderSettings(entry.FolderId, appDefaults));
    }

    public ConnectionSettings ResolveFolderSettings(Guid? folderId, ConnectionSettings appDefaults)
    {
        ArgumentNullException.ThrowIfNull(appDefaults);
        var effective = appDefaults;
        foreach (var folder in GetFolderChain(folderId))
        {
            effective = folder.Overrides.InheritFrom(effective);
        }

        return effective;
    }
}
