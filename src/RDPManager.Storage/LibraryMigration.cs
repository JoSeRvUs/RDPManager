using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using RDPManager.Core.Connections;

namespace RDPManager.Storage;

/// <summary>Brings library.json files of older versions up to <see cref="LibraryData.CurrentSchemaVersion"/>.</summary>
public static class LibraryMigration
{
    public static DocumentFormat Format { get; } = new(StorageJson.Options)
    {
        Encrypted = true,
        Migrate = document => Apply(document, LegacySavedPasswords.Forget),
    };

    /// <summary>
    /// Version 1 to 2: saved passwords are gone. A connection that used one keeps its user name and asks for the
    /// password; <paramref name="forgetPassword"/> deletes the old secret from Windows Credential Manager.
    /// </summary>
    public static bool Apply(JsonObject document, Action<Guid> forgetPassword)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(forgetPassword);
        if (Find(document, "schemaVersion") is JsonValue v && v.TryGetValue<int>(out var version) && version >= LibraryData.CurrentSchemaVersion)
        {
            return false;
        }

        var accounts = new Dictionary<Guid, (JsonNode? UserName, JsonNode? Domain)>();
        if (Find(document, "storedCredentials") is JsonArray stored)
        {
            foreach (var credential in stored.OfType<JsonObject>())
            {
                if (Guid.TryParse(Text(Find(credential, "id")), out var id))
                {
                    accounts[id] = (Find(credential, "userName")?.DeepClone(), Find(credential, "domain")?.DeepClone());
                }
            }
        }

        foreach (var connection in (Find(document, "connections") as JsonArray ?? []).OfType<JsonObject>())
        {
            if (Find(connection, "credential") is not JsonObject credential || !IsStored(Find(credential, "source")))
            {
                continue;
            }

            if (Guid.TryParse(Text(Find(credential, "storedCredentialId")), out var id) && accounts.TryGetValue(id, out var account))
            {
                if (string.IsNullOrWhiteSpace(Text(Find(connection, "userName"))) && account.UserName is not null)
                {
                    Set(connection, "userName", account.UserName.DeepClone());
                    Set(connection, "domain", account.Domain?.DeepClone());
                }
            }

            Remove(connection, "credential"); // the default: ask when connecting
        }

        Remove(document, "storedCredentials");
        Set(document, "schemaVersion", LibraryData.CurrentSchemaVersion);
        foreach (var id in accounts.Keys)
        {
            forgetPassword(id);
        }

        return true;
    }

    private static bool IsStored(JsonNode? source) =>
        source is JsonValue value
        && ((value.TryGetValue<string>(out var text) && string.Equals(text, "Stored", StringComparison.OrdinalIgnoreCase))
            || (value.TryGetValue<int>(out var number) && number == 1));

    // The files are written in camelCase but read case-insensitively, so a hand-edited file may differ.
    private static JsonNode? Find(JsonObject node, string name) =>
        node.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    private static void Remove(JsonObject node, string name)
    {
        foreach (var key in node.Where(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Key).ToList())
        {
            node.Remove(key);
        }
    }

    private static void Set(JsonObject node, string name, JsonNode? value)
    {
        Remove(node, name);
        if (value is not null)
        {
            node[name] = value;
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}

/// <summary>
/// Deletes the passwords that versions before 0.4 saved in Windows Credential Manager ("RDPManager:v2:cred:{id}") when a
/// library is migrated.
/// </summary>
public static class LegacySavedPasswords
{
    public static string TargetFor(Guid id) => $"RDPManager:v2:cred:{id}";

    public static void Forget(Guid id) => NativeMethods.CredDelete(TargetFor(id), NativeMethods.CredTypeGeneric, 0);

    private static class NativeMethods
    {
        public const uint CredTypeGeneric = 1;

        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CredDelete(string target, uint type, uint flags);
    }
}
