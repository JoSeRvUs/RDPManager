namespace RDPManager.Storage;

/// <summary>Where the app keeps its files.</summary>
public sealed class AppDataPaths(string dataRoot, string logDirectory)
{
    /// <summary>Environment variable that redirects all data and logs (testing, portable use).</summary>
    public const string OverrideVariable = "RDPMANAGER_DATA_DIR";

    public static AppDataPaths Default { get; } = Environment.GetEnvironmentVariable(OverrideVariable) is { Length: > 0 } root
        ? new(Path.GetFullPath(root), Path.Combine(Path.GetFullPath(root), "logs"))
        : new(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RDPManager", "v2"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RDPManager", "logs"));

    public string DataRoot { get; } = dataRoot;
    public string LogDirectory { get; } = logDirectory;
    public string LibraryFile => Path.Combine(DataRoot, "library.json");
    public string SettingsFile => Path.Combine(DataRoot, "settings.json");

    public string UpdateDirectory => Path.Combine(Path.GetDirectoryName(LogDirectory)!, "updates");

    public string BackupDirectory => Path.Combine(DataRoot, "backups");
}
