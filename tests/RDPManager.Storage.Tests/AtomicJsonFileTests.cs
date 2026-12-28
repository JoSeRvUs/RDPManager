using RDPManager.Core.Connections;
using Xunit;

namespace RDPManager.Storage.Tests;

public sealed class AtomicJsonFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rdpm-tests-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_dir, "library.json");
    private string BackupDir => Path.Combine(_dir, "backups");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static LibraryData Sample(string name) => new()
    {
        Connections = [new ConnectionEntry { Id = Guid.NewGuid(), Name = name, Host = name + ".corp" }],
    };

    [Fact]
    public void SaveThenLoad_RoundTripsTheLibrary()
    {
        var original = Sample("dc01") with
        {
            Connections = [new ConnectionEntry { Id = Guid.NewGuid(), Name = "dc01", Host = "dc01.corp", UserName = "admin", Domain = "CORP" }],
        };

        AtomicJsonFile.Save(FilePath, original, StorageJson.Options, BackupDir);
        var loaded = AtomicJsonFile.Load<LibraryData>(FilePath, StorageJson.Options);

        Assert.Equal(JsonLoadStatus.Loaded, loaded.Status);
        Assert.Equal("dc01", loaded.Value!.Connections.Single().Name);
        Assert.Equal("CORP", loaded.Value.Connections.Single().Domain);
        Assert.Equal(CredentialSource.Prompt, loaded.Value.Connections.Single().Credential.Source);
    }

    [Fact]
    public void Save_DoesNotWriteComputedProperties()
    {
        AtomicJsonFile.Save(FilePath, Sample("dc01"), StorageJson.Options, BackupDir);

        var json = File.ReadAllText(FilePath);
        Assert.DoesNotContain("displayAddress", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_KeepsAtMostFiveBackups()
    {
        for (var i = 0; i < 8; i++)
        {
            AtomicJsonFile.Save(FilePath, Sample("v" + i), StorageJson.Options, BackupDir);
            Thread.Sleep(5);
        }

        Assert.Equal(5, AtomicJsonFile.GetBackups(BackupDir, "library.json").Count);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void Load_QuarantinesACorruptFile_InsteadOfOverwritingIt()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ this is not json");

        var result = AtomicJsonFile.Load<LibraryData>(FilePath, StorageJson.Options);

        Assert.Equal(JsonLoadStatus.Quarantined, result.Status);
        Assert.False(File.Exists(FilePath));
        Assert.True(File.Exists(result.QuarantinePath));
        Assert.Equal("{ this is not json", File.ReadAllText(result.QuarantinePath!));
    }

    [Fact]
    public void Load_ReportsMissing_WhenNoFileExists()
    {
        Assert.Equal(JsonLoadStatus.Missing, AtomicJsonFile.Load<LibraryData>(FilePath, StorageJson.Options).Status);
    }

    [Fact]
    public void Store_IsReadOnlyAfterCorruption_AndCanRestoreTheLatestBackup()
    {
        var store = new JsonDocumentStore<LibraryData>(FilePath, BackupDir, LibraryData.Empty, StorageJson.Options);
        store.Load();
        store.Update(_ => Sample("first"));
        store.Update(_ => Sample("second"));
        File.WriteAllText(FilePath, "garbage");

        store.Load();

        Assert.True(store.IsReadOnly);
        Assert.NotNull(store.LoadProblem);
        Assert.Throws<InvalidOperationException>(() => store.Update(l => l));

        Assert.True(store.TryRestoreLatestBackup());
        Assert.False(store.IsReadOnly);
        Assert.Equal("first", store.Current.Connections.Single().Name);
    }
}
