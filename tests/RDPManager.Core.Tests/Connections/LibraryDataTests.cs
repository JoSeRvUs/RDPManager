using RDPManager.Core.Connections;
using Xunit;

namespace RDPManager.Core.Tests.Connections;

public sealed class LibraryDataTests
{
    private static readonly Guid Infra = Guid.NewGuid();
    private static readonly Guid Ad = Guid.NewGuid();

    private static LibraryData CreateLibrary(ConnectionSettings? infraOverrides = null, ConnectionSettings? adOverrides = null) => new()
    {
        Folders =
        [
            new Folder { Id = Infra, Name = "Infra", Overrides = infraOverrides ?? ConnectionSettings.Empty },
            new Folder { Id = Ad, ParentId = Infra, Name = "AD", Overrides = adOverrides ?? ConnectionSettings.Empty },
        ],
    };

    [Fact]
    public void GetFolderChain_ReturnsRootFirst()
    {
        var chain = CreateLibrary().GetFolderChain(Ad);

        Assert.Equal(["Infra", "AD"], chain.Select(f => f.Name));
    }

    [Fact]
    public void GetFolderPath_JoinsNames()
    {
        Assert.Equal("Infra / AD", CreateLibrary().GetFolderPath(Ad));
        Assert.Equal(string.Empty, CreateLibrary().GetFolderPath(null));
    }

    [Fact]
    public void GetFolderChain_StopsOnCycles()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var library = new LibraryData
        {
            Folders =
            [
                new Folder { Id = a, ParentId = b, Name = "A" },
                new Folder { Id = b, ParentId = a, Name = "B" },
            ],
        };

        var chain = library.GetFolderChain(a);

        Assert.Equal(2, chain.Count);
    }

    [Fact]
    public void ResolveSettings_AppliesAppDefaultsThenFoldersThenConnection()
    {
        var library = CreateLibrary(
            infraOverrides: new ConnectionSettings { RedirectSmartCards = true, GatewayHost = "gw.corp" },
            adOverrides: new ConnectionSettings { RedirectSmartCards = false });
        var entry = new ConnectionEntry
        {
            Id = Guid.NewGuid(),
            Name = "DC01",
            Host = "dc01",
            FolderId = Ad,
            Overrides = new ConnectionSettings { RedirectClipboard = false },
        };

        var effective = library.ResolveSettings(entry, ConnectionSettings.SecureDefaults);

        Assert.False(effective.RedirectSmartCards);       // AD overrides Infra
        Assert.Equal("gw.corp", effective.GatewayHost);   // inherited from Infra
        Assert.False(effective.RedirectClipboard);        // connection overrides defaults
        Assert.False(effective.RedirectPrinters);         // from secure defaults
    }

    [Fact]
    public void IsSameOrDescendant_DetectsSubfolders()
    {
        var library = CreateLibrary();

        Assert.True(library.IsSameOrDescendant(Infra, Ad));
        Assert.True(library.IsSameOrDescendant(Ad, Ad));
        Assert.False(library.IsSameOrDescendant(Ad, Infra));
        Assert.False(library.IsSameOrDescendant(Ad, null));
    }
}
