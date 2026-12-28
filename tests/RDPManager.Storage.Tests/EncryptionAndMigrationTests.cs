using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RDPManager.Core.Connections;
using Xunit;

namespace RDPManager.Storage.Tests;

/// <summary>Data files encrypted for the Windows user, and libraries of versions that still saved passwords.</summary>
public sealed class EncryptionAndMigrationTests : IDisposable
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
        Connections = [new ConnectionEntry { Id = Guid.NewGuid(), Name = name, Host = name + ".corp", UserName = "admin" }],
    };

    [Fact]
    public void Protect_RoundTrips_AndHidesThePlainText()
    {
        var plain = "{\"host\":\"dc01.corp\"}"u8.ToArray();

        var protectedBytes = UserDataProtection.Protect(plain);

        Assert.True(UserDataProtection.IsProtected(protectedBytes));
        Assert.DoesNotContain("dc01", Encoding.UTF8.GetString(protectedBytes), StringComparison.Ordinal);
        Assert.Equal(plain, UserDataProtection.Unprotect(protectedBytes));
        Assert.False(UserDataProtection.IsProtected(plain));
    }

    [Fact]
    public void EncryptedStore_WritesNoPlainText_AndReadsItBack()
    {
        var store = new JsonDocumentStore<LibraryData>(FilePath, BackupDir, LibraryData.Empty, StorageJson.Encrypted);
        store.Load();
        store.Update(_ => Sample("first"));
        store.Update(_ => Sample("second"));

        Assert.True(UserDataProtection.IsProtected(File.ReadAllBytes(FilePath)));
        Assert.All(AtomicJsonFile.GetBackups(BackupDir, "library.json"), b => Assert.True(UserDataProtection.IsProtected(File.ReadAllBytes(b))));

        var reloaded = new JsonDocumentStore<LibraryData>(FilePath, BackupDir, LibraryData.Empty, StorageJson.Encrypted);
        reloaded.Load();
        Assert.Equal("second", reloaded.Current.Connections.Single().Name);
        Assert.True(reloaded.TryRestoreLatestBackup());
        Assert.Equal("first", reloaded.Current.Connections.Single().Name);
    }

    [Fact]
    public void APlainFile_IsEncryptedOnLoad_WithItsBackups()
    {
        AtomicJsonFile.Save(FilePath, Sample("old"), StorageJson.Options, BackupDir);
        AtomicJsonFile.Save(FilePath, Sample("current"), StorageJson.Options, BackupDir);
        Assert.False(UserDataProtection.IsProtected(File.ReadAllBytes(FilePath)));

        var store = new JsonDocumentStore<LibraryData>(FilePath, BackupDir, LibraryData.Empty, StorageJson.Encrypted);
        store.Load();

        Assert.Equal("current", store.Current.Connections.Single().Name);
        Assert.True(UserDataProtection.IsProtected(File.ReadAllBytes(FilePath)));
        var backups = AtomicJsonFile.GetBackups(BackupDir, "library.json");
        Assert.NotEmpty(backups);
        Assert.All(backups, b => Assert.True(UserDataProtection.IsProtected(File.ReadAllBytes(b))));
    }

    [Fact]
    public void AFileEncryptedForSomeoneElse_IsQuarantined_NotOverwritten()
    {
        Directory.CreateDirectory(_dir);
        var foreign = UserDataProtection.Protect("{}"u8);
        foreign[^1] ^= 0xFF; // damaged, or another user's key: either way it can't be decrypted
        File.WriteAllBytes(FilePath, foreign);

        var result = AtomicJsonFile.Load<LibraryData>(FilePath, StorageJson.Encrypted);

        Assert.Equal(JsonLoadStatus.Quarantined, result.Status);
        Assert.Contains("another Windows account", result.Error, StringComparison.Ordinal);
        Assert.Equal(foreign, File.ReadAllBytes(result.QuarantinePath!));
    }

    private const string Version1 = """
    {
      "schemaVersion": 1,
      "connections": [
        { "id": "6f1c1a3e-0000-0000-0000-000000000001", "name": "Saved", "host": "a.corp",
          "credential": { "source": "Stored", "storedCredentialId": "6f1c1a3e-0000-0000-0000-0000000000aa" } },
        { "id": "6f1c1a3e-0000-0000-0000-000000000002", "name": "Own name", "host": "b.corp", "userName": "me",
          "credential": { "source": "Stored", "storedCredentialId": "6f1c1a3e-0000-0000-0000-0000000000aa" } },
        { "id": "6f1c1a3e-0000-0000-0000-000000000003", "name": "Asks", "host": "c.corp", "credential": { "source": "Prompt" } }
      ],
      "storedCredentials": [ { "id": "6f1c1a3e-0000-0000-0000-0000000000aa", "userName": "admin", "domain": "CORP" } ]
    }
    """;

    [Fact]
    public void Version1_LosesItsSavedPasswords_ButKeepsTheUserNames()
    {
        var forgotten = new List<Guid>();
        var document = JsonNode.Parse(Version1)!.AsObject();

        Assert.True(LibraryMigration.Apply(document, forgotten.Add));
        var library = document.Deserialize<LibraryData>(StorageJson.Options)!;

        Assert.Equal(LibraryData.CurrentSchemaVersion, library.SchemaVersion);
        Assert.DoesNotContain("storedCredentials", document.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        var saved = library.Connections.Single(c => c.Name == "Saved");
        Assert.Equal(("admin", "CORP"), (saved.UserName, saved.Domain));
        Assert.Equal(CredentialSource.Prompt, saved.Credential.Source);
        Assert.Equal("me", library.Connections.Single(c => c.Name == "Own name").UserName); // its own name wins
        Assert.All(library.Connections, c => Assert.Equal(CredentialSource.Prompt, c.Credential.Source));
        Assert.Equal([Guid.Parse("6f1c1a3e-0000-0000-0000-0000000000aa")], forgotten);
    }

    [Fact]
    public void ACurrentLibrary_IsNotMigrated()
    {
        var document = JsonNode.Parse("""{ "schemaVersion": 2, "connections": [] }""")!.AsObject();
        Assert.False(LibraryMigration.Apply(document, _ => throw new InvalidOperationException("nothing to forget")));
    }

    [Fact]
    public void TheLibraryStore_MigratesAndEncryptsAVersion1File()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, Version1);
        var forgotten = new List<Guid>();
        var format = LibraryMigration.Format with { Migrate = d => LibraryMigration.Apply(d, forgotten.Add) };

        var store = new JsonDocumentStore<LibraryData>(FilePath, BackupDir, LibraryData.Empty, format);
        store.Load();

        Assert.False(store.IsReadOnly);
        Assert.Equal(3, store.Current.Connections.Count);
        Assert.Single(forgotten);
        var plain = Encoding.UTF8.GetString(UserDataProtection.Unprotect(File.ReadAllBytes(FilePath)));
        Assert.DoesNotContain("storedCredential", plain, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Stored", plain, StringComparison.Ordinal);
    }
}
