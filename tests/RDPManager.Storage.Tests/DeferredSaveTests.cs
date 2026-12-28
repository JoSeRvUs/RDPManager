using RDPManager.Core.Connections;
using Xunit;

namespace RDPManager.Storage.Tests;

public sealed class DeferredSaveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rdpm-deferred-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private JsonDocumentStore<LibraryData> NewStore()
    {
        var store = new JsonDocumentStore<LibraryData>(Path.Combine(_dir, "library.json"), Path.Combine(_dir, "backups"), LibraryData.Empty, StorageJson.Options);
        store.Load();
        return store;
    }

    private static LibraryData WithConnection(LibraryData l, string name) =>
        l with { Connections = [.. l.Connections, new ConnectionEntry { Id = Guid.NewGuid(), Name = name, Host = name }] };

    [Fact]
    public void UpdateDeferred_PublishesImmediately_AndFlushWritesTheFile()
    {
        var store = NewStore();

        store.UpdateDeferred(l => WithConnection(l, "a"), delayMilliseconds: 60_000);

        Assert.Single(store.Current.Connections);
        Assert.True(store.HasPendingChanges);
        store.Flush();
        Assert.False(store.HasPendingChanges);
        var reloaded = NewStore();
        Assert.Equal("a", reloaded.Current.Connections.Single().Name);
    }

    [Fact]
    public void UpdateDeferred_CoalescesABurstIntoTheLatestState()
    {
        var store = NewStore();

        for (var i = 0; i < 20; i++)
        {
            store.UpdateDeferred(l => WithConnection(l, "c" + i), delayMilliseconds: 50);
        }

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (store.HasPendingChanges && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(20);
        }

        Assert.False(store.HasPendingChanges);
        Assert.Equal(20, NewStore().Current.Connections.Count);
    }
}
