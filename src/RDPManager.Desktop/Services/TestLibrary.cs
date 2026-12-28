using System.Diagnostics;
using System.Security.Cryptography;
using RDPManager.Storage;

namespace RDPManager.Desktop.Services;

/// <summary>
/// Debug builds open the large test library in its own data folder, never the user's. Changes are kept until the sample
/// changes.
/// </summary>
internal static class TestLibrary
{
    public static bool IsActive { get; private set; }

    /// <summary>Call before anything reads <see cref="AppDataPaths.Default"/>.</summary>
    [Conditional("DEBUG")]
    public static void Use()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "TestLibrary");
        if (Environment.GetEnvironmentVariable(AppDataPaths.OverrideVariable) is { Length: > 0 } || !Directory.Exists(source))
        {
            return;
        }

        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RDPManager", "test-library");
        Prepare(source, folder);
        Environment.SetEnvironmentVariable(AppDataPaths.OverrideVariable, folder);
        IsActive = true;
    }

    /// <summary>Copies the sample into <paramref name="folder"/>, unless that version of it is there already.</summary>
    internal static void Prepare(string source, string folder)
    {
        var stamp = Path.Combine(folder, "sample.sha256");
        var files = Directory.GetFiles(source, "*.json").Order(StringComparer.Ordinal).ToList();
        var version = string.Join(Environment.NewLine, files.Select(f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));
        if (File.Exists(stamp) && File.ReadAllText(stamp) == version)
        {
            return;
        }

        Directory.CreateDirectory(folder);
        foreach (var file in files)
        {
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), overwrite: true);
        }

        File.WriteAllText(stamp, version);
    }
}
