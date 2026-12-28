using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Serilog;

namespace RDPManager.Desktop.Services;

/// <summary>
/// Downloads the setup of a release and starts it. Size and SHA-256 must be what GitHub reports, after the download and again
/// right before the start.
/// </summary>
internal sealed class UpdateInstaller(string folder, HttpMessageHandler? handler = null)
{
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Installed by our setup (its uninstaller is next to the app), so a newer setup can replace it. Not so for the zip.</summary>
    public static bool IsInstalled { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    internal Action<ProcessStartInfo> Launch { get; init; } = info => Process.Start(info)?.Dispose();

    /// <returns>The path of the verified setup.</returns>
    /// <exception cref="InvalidDataException">The file is not the one GitHub describes.</exception>
    /// <exception cref="HttpRequestException">The download failed.</exception>
    public async Task<string> DownloadAsync(UpdateInfo update, IProgress<int> progress, CancellationToken cancellation)
    {
        var package = update.Package ?? throw new InvalidOperationException("The release has no setup.");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, UpdateCheck.SetupName(update.Version));
        if (File.Exists(file) && await IsIntactAsync(file, package, cancellation).ConfigureAwait(false))
        {
            return file; // downloaded before, installed "later"
        }

        var part = file + ".part";
        using var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        stall.CancelAfter(StallTimeout);
        try
        {
            using var response = await client.GetAsync(package.Address, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using (var source = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false))
            await using (var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[128 * 1024];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
                {
                    done += read;
                    if (done > package.Size)
                    {
                        throw new InvalidDataException("The download is larger than announced.");
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), stall.Token).ConfigureAwait(false);
                    progress.Report((int)(done * 100 / package.Size));
                    stall.CancelAfter(StallTimeout);
                }
            }

            if (!await IsIntactAsync(part, package, cancellation).ConfigureAwait(false))
            {
                throw new InvalidDataException("The download does not match its checksum.");
            }

            File.Move(part, file, overwrite: true);
            return file;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new HttpRequestException("The download stalled.");
        }
        finally
        {
            Delete(part);
        }
    }

    /// <summary>Starts the setup, which waits for this process to end, replaces the app and starts it again.</summary>
    /// <exception cref="InvalidDataException">The file changed since the download.</exception>
    public void Start(string file, UpdatePackage package)
    {
        // Open while it is checked and started, so nothing can replace it in between.
        using var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (held.Length != package.Size || !Matches(SHA256.HashData(held), package))
        {
            throw new InvalidDataException("The setup does not match its checksum.");
        }

        var info = new ProcessStartInfo(file) { UseShellExecute = false };
        info.ArgumentList.Add("/SILENT");
        info.ArgumentList.Add("/NORESTART");
        info.ArgumentList.Add(string.Create(CultureInfo.InvariantCulture, $"/WAITPID={Environment.ProcessId}"));
        info.ArgumentList.Add("/STARTAPP=1");
        Launch(info);
    }

    /// <summary>Removes setups that are not needed any more. One that is still running is removed next time.</summary>
    public void CleanUp(string current)
    {
        if (!Directory.Exists(folder) || !AppVersion.TryParse(current, out var running))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var isNewer = AppVersion.TryParse(UpdateCheck.VersionOfSetup(Path.GetFileName(file)), out var version) && version.CompareTo(running) > 0;
            if (!isNewer)
            {
                Delete(file);
            }
        }
    }

    private static async Task<bool> IsIntactAsync(string file, UpdatePackage package, CancellationToken cancellation)
    {
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        return stream.Length == package.Size && Matches(await SHA256.HashDataAsync(stream, cancellation).ConfigureAwait(false), package);
    }

    private static bool Matches(byte[] hash, UpdatePackage package) =>
        Convert.ToHexString(hash).Equals(package.Sha256, StringComparison.OrdinalIgnoreCase);

    private static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Information("{File} is still in use", Path.GetFileName(file));
        }
    }
}
