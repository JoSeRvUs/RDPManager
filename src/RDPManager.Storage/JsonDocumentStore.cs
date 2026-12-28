using System.Security.Cryptography;
using System.Text.Json;

namespace RDPManager.Storage;

/// <summary>
/// The single owner of one document (library or settings). <see cref="Update"/> saves first, then publishes. After a corrupt
/// file it is read-only until the user restores a backup or starts fresh.
/// </summary>
public sealed class JsonDocumentStore<T>(string path, string backupDirectory, T emptyValue, DocumentFormat format) : IDisposable
    where T : class
{
    private readonly T _emptyValue = emptyValue;

    public JsonDocumentStore(string path, string backupDirectory, T emptyValue, JsonSerializerOptions options)
        : this(path, backupDirectory, emptyValue, new DocumentFormat(options))
    {
    }

    public T Current { get; private set; } = emptyValue;

    public bool IsReadOnly { get; private set; }

    /// <summary>Set when the file could not be loaded; explains what happened and where the broken file went.</summary>
    public string? LoadProblem { get; private set; }

    public string FilePath => path;

    public event EventHandler? Changed;

    public void Load()
    {
        var result = AtomicJsonFile.Load<T>(path, format);
        switch (result.Status)
        {
            case JsonLoadStatus.Loaded:
                Current = result.Value!;
                IsReadOnly = false;
                LoadProblem = null;
                if (result.NeedsRewrite)
                {
                    Rewrite();
                }

                break;
            case JsonLoadStatus.Missing:
                Current = _emptyValue;
                IsReadOnly = false;
                LoadProblem = null;
                break;
            case JsonLoadStatus.Quarantined:
                Current = _emptyValue;
                IsReadOnly = true;
                LoadProblem = $"{Path.GetFileName(path)} unreadable: {result.Error}\nKept as {result.QuarantinePath}";
                break;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Update(Func<T, T> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (IsReadOnly)
        {
            throw new InvalidOperationException("Read-only: data file unreadable");
        }

        var next = change(Current);
        lock (_saveGate)
        {
            _saveDebounce?.Cancel();
            AtomicJsonFile.Save(path, next, format, backupDirectory);
            Current = next;
            _dirty = false;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private readonly Lock _saveGate = new();
    private CancellationTokenSource? _saveDebounce;
    private volatile bool _dirty;

    /// <summary>Raised (on a background thread) when a deferred save fails. The change stays in memory and dirty.</summary>
    public event EventHandler<Exception>? SaveFailed;

    /// <summary>
    /// For small, frequent edits: publishes at once and writes shortly afterwards in the background, bursts as one write.
    /// Call <see cref="Flush"/> on exit.
    /// </summary>
    public void UpdateDeferred(Func<T, T> change, int delayMilliseconds = 300)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (IsReadOnly)
        {
            throw new InvalidOperationException("Read-only: data file unreadable");
        }

        CancellationTokenSource debounce;
        lock (_saveGate)
        {
            Current = change(Current);
            _dirty = true;
            _saveDebounce?.Cancel();
            _saveDebounce?.Dispose();
            debounce = _saveDebounce = new CancellationTokenSource();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMilliseconds, debounce.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            SaveIfDirty();
        });
    }

    public void Flush()
    {
        lock (_saveGate)
        {
            _saveDebounce?.Cancel();
        }

        SaveIfDirty();
    }

    public bool HasPendingChanges => _dirty;

    public void Dispose()
    {
        Flush();
        lock (_saveGate)
        {
            _saveDebounce?.Dispose();
            _saveDebounce = null;
        }
    }

    private void SaveIfDirty()
    {
        lock (_saveGate)
        {
            if (!_dirty)
            {
                return;
            }

            try
            {
                AtomicJsonFile.Save(path, Current, format, backupDirectory);
                _dirty = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SaveFailed?.Invoke(this, ex);
            }
        }
    }

    public bool TryRestoreLatestBackup()
    {
        foreach (var backup in AtomicJsonFile.GetBackups(backupDirectory, Path.GetFileName(path)))
        {
            try
            {
                var value = AtomicJsonFile.Decode<T>(File.ReadAllBytes(backup), format, out _);
                AtomicJsonFile.Save(path, value, format, backupDirectory);
                Current = value;
                IsReadOnly = false;
                LoadProblem = null;
                Changed?.Invoke(this, EventArgs.Empty);
                return true;
            }
            catch (Exception ex) when (ex is JsonException or CryptographicException)
            {
                // Try the next older backup.
            }
        }

        return false;
    }

    /// <summary>
    /// Writes a file of an older form in the current one, and encrypts the backups made before, so no plain copy stays
    /// behind.
    /// </summary>
    private void Rewrite()
    {
        try
        {
            lock (_saveGate)
            {
                AtomicJsonFile.Save(path, Current, format, backupDirectory);
                if (format.Encrypted)
                {
                    AtomicJsonFile.ProtectBackups(backupDirectory, Path.GetFileName(path));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            _dirty = true; // tried again with the next save
            SaveFailed?.Invoke(this, ex);
        }
    }

    public void StartFresh()
    {
        IsReadOnly = false;
        LoadProblem = null;
        Update(_ => _emptyValue);
    }
}
