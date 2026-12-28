using RDPManager.Core.Connections;
using RDPManager.Integrations.CyberArk;

namespace RDPManager.Desktop.ViewModels;

/// <summary>Remote Desktop files (.rdp): add them to the library, or connect once.</summary>
public sealed partial class MainViewModel
{
    private const string RdpExtension = ".rdp";

    internal string? StartupFile { get; init; }

    /// <summary>Connects without adding anything to the library. Asks first: the file may come from anybody.</summary>
    internal async Task OpenRdpFileAsync(string path)
    {
        try
        {
            var (file, cyberArk) = await ReadRdpFileAsync(path);
            if (cyberArk is not null)
            {
                if (await _dialogs.ConfirmAsync("Open connection", $"{cyberArk.Target.Computer} (CyberArk: {cyberArk.GatewayHost})", "Connect"))
                {
                    await ConnectCyberArkAsync(EntryFor(cyberArk), reuse: null, cyberArk);
                }
            }
            else if (file.Entry is not { } entry)
            {
                await _dialogs.ShowMessageAsync("File not opened", $"{Path.GetFileName(path)}: {file.Problem}");
            }
            else if (await _dialogs.ConfirmAsync("Open connection", $"{Describe(entry)}{NotSharedText([file])}", "Connect"))
            {
                await ConnectEntryAsync(entry, reuse: null);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("File not opened", ex.Message);
        }
    }

    private async Task ImportRdpFilesAsync(IReadOnlyList<string> paths)
    {
        var files = new List<(string Name, RdpFile File)>();
        var fromCyberArk = new List<InfrastructureAccessConnection>();
        foreach (var path in paths)
        {
            var (file, cyberArk) = await ReadRdpFileAsync(path);
            if (cyberArk is not null)
            {
                fromCyberArk.Add(cyberArk);
            }
            else
            {
                files.Add((Path.GetFileName(path), file));
            }
        }

        var known = Library.Connections.Select(Key).ToHashSet();
        var entries = fromCyberArk.Select(EntryFor).Concat(files.Select(f => f.File.Entry).OfType<ConnectionEntry>()).Where(e => known.Add(Key(e))).ToList();
        var problems = files.Where(f => f.File.Problem is not null).Select(f => $"\n{f.Name}: {f.File.Problem}").ToList();
        var skipped = problems.Count == 0 ? string.Empty : $"\n\nNot supported:{string.Concat(problems)}";
        if (entries.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Nothing to import", $"Already in library{skipped}");
            return;
        }

        var list = string.Concat(entries.Take(8).Select(e => $"\n{e.Name}: {Describe(e)}")) + (entries.Count > 8 ? $"\n+ {entries.Count - 8} more" : string.Empty);
        var question = $"Connections: {entries.Count}\n{list}{NotSharedText(files.Select(f => f.File))}{skipped}";
        if (await _dialogs.ConfirmAsync("Import connections", question, "Import"))
        {
            TryUpdateLibrary(l => l with { Connections = [.. l.Connections, .. entries] });
            if (fromCyberArk.Count > 0)
            {
                SetUpCyberArkFrom(fromCyberArk[0]);
            }
        }

        static (string, string, int) Key(ConnectionEntry e) => (e.Name.ToUpperInvariant(), e.Host.ToUpperInvariant(), e.Port);
    }

    /// <summary>The file, and what it says when it comes from CyberArk's portal.</summary>
    private static async Task<(RdpFile File, InfrastructureAccessConnection? CyberArk)> ReadRdpFileAsync(string path)
    {
        var text = await File.ReadAllTextAsync(path); // UTF-16 or UTF-8 by its byte order mark
        return (RdpFile.Parse(text, Path.GetFileNameWithoutExtension(path)), InfrastructureAccessConnection.Parse(text));
    }

    /// <summary>The gateway is named too: it receives the sign-in.</summary>
    private static string Describe(ConnectionEntry entry) =>
        entry.Overrides.CyberArk is { } access ? $"{entry.DisplayAddress} (CyberArk: {access.DisplayName})"
        : entry.Overrides.GatewayHost is { } gateway ? $"{entry.DisplayAddress} (gateway: {gateway})" : entry.DisplayAddress;

    private static string NotSharedText(IEnumerable<RdpFile> files)
    {
        var wanted = files.SelectMany(f => f.NotShared).Distinct().ToList();
        return wanted.Count == 0 ? string.Empty : $"\n\nNot shared: {string.Join(", ", wanted)}";
    }
}
