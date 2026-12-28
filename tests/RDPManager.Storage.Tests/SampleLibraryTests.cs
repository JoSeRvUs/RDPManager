using RDPManager.Core.Connections;
using Xunit;

namespace RDPManager.Storage.Tests;

/// <summary>The generated sample library (tools/New-SampleLibrary.ps1) must always load and be consistent.</summary>
public sealed class SampleLibraryTests
{
    private static LibraryData Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample-large-library.json");
        var result = AtomicJsonFile.Load<LibraryData>(path, StorageJson.Options);
        Assert.True(result.Status == JsonLoadStatus.Loaded, $"{result.Status}: {result.Error}");
        return result.Value!;
    }

    [Fact]
    public void SampleLibrary_IsLargeAndConsistent()
    {
        var library = Load();

        Assert.True(library.Connections.Count >= 1000, $"only {library.Connections.Count} connections");
        Assert.True(library.Folders.Count >= 200);
        var folderIds = library.Folders.Select(f => f.Id).ToHashSet();
        Assert.All(library.Folders, f => Assert.True(f.ParentId is null || folderIds.Contains(f.ParentId.Value)));
        Assert.All(library.Connections, c => Assert.True(c.FolderId is null || folderIds.Contains(c.FolderId.Value)));
        Assert.Equal(library.Connections.Count, library.Connections.Select(c => c.Id).Distinct().Count());
        Assert.Equal(16, library.Folders.Max(f => library.GetFolderChain(f.Id).Count)); // deep enough to test narrow panels
        Assert.True(library.Folders.Count(f => f.Color is not null) >= 150);
        Assert.True(library.Connections.Select(c => (c.Icon, c.IconColor)).Distinct().Count() >= 240); // every icon in every colour
    }

    [Fact]
    public void SampleLibrary_UsesInheritanceAndIconsFromTheV1Set()
    {
        var library = Load();

        Assert.Contains(library.Connections, c => c.Icon == ConnectionIcon.Database);
        Assert.Contains(library.Connections, c => c.IsFavorite);
        var production = library.Folders.First(f => f.Name == "Production");
        var inProduction = library.Connections.First(c => c.FolderId == production.Id);
        Assert.Equal(ServerAuthenticationMode.Require, library.ResolveSettings(inProduction, ConnectionSettings.SecureDefaults).ServerAuthentication);
        var azure = library.Folders.First(f => f.Name == "Azure");
        var underAzure = library.Connections.First(c => library.IsSameOrDescendant(azure.Id, c.FolderId));
        Assert.Equal("rdgw.azure.example", library.ResolveSettings(underAzure, ConnectionSettings.SecureDefaults).GatewayHost);
    }
}
