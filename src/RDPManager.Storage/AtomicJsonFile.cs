using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RDPManager.Storage;

public enum JsonLoadStatus
{
    Missing = 0,
    Loaded = 1,

    /// <summary>The file could not be read; it was moved aside (never overwritten).</summary>
    Quarantined = 2,
}

/// <summary>
/// The outcome of reading a data file. <c>NeedsRewrite</c>: the file was read, but is stored in an older way
/// (not encrypted, or an older schema).
/// </summary>
public sealed record JsonLoadResult<T>(JsonLoadStatus Status, T? Value, string? QuarantinePath, string? Error, bool NeedsRewrite = false)
    where T : class;

public sealed record DocumentFormat(JsonSerializerOptions Options)
{
    /// <summary>Encrypt the file for the current Windows user (<see cref="UserDataProtection"/>). Plain files are still read.</summary>
    public bool Encrypted { get; init; }

    /// <summary>Brings an older file up to date before it is read. Returns true when it changed something.</summary>
    public Func<JsonObject, bool>? Migrate { get; init; }
}

/// <summary>
/// Crash-safe JSON files: written to a temp file, then swapped in atomically with a backup. A file that can't be read is
/// moved aside, never silently replaced.
/// </summary>
public static class AtomicJsonFile
{
    public static JsonLoadResult<T> Load<T>(string path, JsonSerializerOptions options)
        where T : class => Load<T>(path, new DocumentFormat(options));

    public static JsonLoadResult<T> Load<T>(string path, DocumentFormat format)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(format);
        if (!File.Exists(path))
        {
            return new JsonLoadResult<T>(JsonLoadStatus.Missing, null, null, null);
        }

        try
        {
            var value = Decode<T>(File.ReadAllBytes(path), format, out var needsRewrite);
            return new JsonLoadResult<T>(JsonLoadStatus.Loaded, value, null, null, needsRewrite);
        }
        catch (Exception ex) when (ex is JsonException or CryptographicException)
        {
            var quarantinePath = string.Create(
                CultureInfo.InvariantCulture,
                $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}");
            File.Move(path, quarantinePath, overwrite: true);
            var error = ex is CryptographicException
                ? "encrypted for another Windows account, or damaged"
                : ex.Message;
            return new JsonLoadResult<T>(JsonLoadStatus.Quarantined, null, quarantinePath, error);
        }
    }

    /// <summary>Reads the bytes of a data file or backup.</summary>
    /// <exception cref="JsonException">Not valid.</exception>
    /// <exception cref="CryptographicException">Encrypted for someone else, or damaged.</exception>
    public static T Decode<T>(byte[] bytes, DocumentFormat format, out bool needsRewrite)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(format);
        var isProtected = UserDataProtection.IsProtected(bytes);
        var json = isProtected ? UserDataProtection.Unprotect(bytes) : bytes;
        try
        {
            needsRewrite = format.Encrypted && !isProtected;
            if (format.Migrate is { } migrate && JsonNode.Parse(json) is JsonObject document && migrate(document))
            {
                needsRewrite = true;
                return document.Deserialize<T>(format.Options) ?? throw new JsonException("no data");
            }

            return JsonSerializer.Deserialize<T>(json, format.Options) ?? throw new JsonException("no data");
        }
        finally
        {
            if (isProtected)
            {
                Array.Clear(json);
            }
        }
    }

    public static void Save<T>(string path, T value, JsonSerializerOptions options, string backupDirectory, int keepBackups = 5) =>
        Save(path, value, new DocumentFormat(options), backupDirectory, keepBackups);

    public static void Save<T>(string path, T value, DocumentFormat format, string backupDirectory, int keepBackups = 5)
    {
        ArgumentNullException.ThrowIfNull(format);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))
            ?? throw new ArgumentException("The path has no directory.", nameof(path));
        Directory.CreateDirectory(directory);

        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, format.Options);
        if (format.Encrypted)
        {
            var plain = bytes;
            bytes = UserDataProtection.Protect(plain);
            Array.Clear(plain);
        }

        var tempPath = path + ".tmp";
        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }

        if (!File.Exists(path))
        {
            File.Move(tempPath, path);
            return;
        }

        Directory.CreateDirectory(backupDirectory);
        var fileName = Path.GetFileName(path);
        var backupPath = Path.Combine(
            backupDirectory,
            string.Create(CultureInfo.InvariantCulture, $"{fileName}.{DateTime.UtcNow:yyyyMMddHHmmssfff}.bak"));
        File.Replace(tempPath, path, backupPath, ignoreMetadataErrors: true);
        PruneBackups(backupDirectory, fileName, keepBackups);
    }

    /// <summary>Encrypts backups that were written before encryption was turned on, so no plain copy stays behind.</summary>
    public static void ProtectBackups(string backupDirectory, string fileName)
    {
        foreach (var backup in GetBackups(backupDirectory, fileName))
        {
            var bytes = File.ReadAllBytes(backup);
            if (!UserDataProtection.IsProtected(bytes))
            {
                File.WriteAllBytes(backup, UserDataProtection.Protect(bytes));
                Array.Clear(bytes);
            }
        }
    }

    public static IReadOnlyList<string> GetBackups(string backupDirectory, string fileName) =>
        Directory.Exists(backupDirectory)
            ? Directory.GetFiles(backupDirectory, fileName + ".*.bak")
                .OrderByDescending(p => p, StringComparer.Ordinal)
                .ToList()
            : [];

    private static void PruneBackups(string backupDirectory, string fileName, int keep)
    {
        foreach (var old in GetBackups(backupDirectory, fileName).Skip(keep))
        {
            File.Delete(old);
        }
    }
}
