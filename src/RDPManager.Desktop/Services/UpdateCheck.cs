using System.Globalization;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace RDPManager.Desktop.Services;

public sealed record UpdateInfo(string Version, Uri Page, UpdatePackage? Package = null);

public sealed record UpdatePackage(Uri Address, long Size, string Sha256);

/// <summary>Asks GitHub for a newer release. The request carries no data about the user, only a generic user agent.</summary>
public sealed class UpdateCheck(string repository, HttpMessageHandler? handler = null)
{
    /// <summary>"owner/name" of the GitHub repository, set at build time (UpdateRepository in the project); null if none.</summary>
    public static string? ConfiguredRepository { get; } =
        typeof(UpdateCheck).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepository")?.Value is { Length: > 0 } value && value.Count(c => c == '/') == 1
            ? value.Trim()
            : null;

    private const long LargestSetup = 500L * 1024 * 1024;
    private const string SetupPrefix = "RDPManager-";
    private const string SetupSuffix = "-setup.exe";

    internal static string SetupName(string version) => SetupPrefix + version + SetupSuffix;

    /// <summary>"1.2.3" of "RDPManager-1.2.3-setup.exe"; empty for any other name.</summary>
    internal static string VersionOfSetup(string name) =>
        name.StartsWith(SetupPrefix, StringComparison.OrdinalIgnoreCase) && name.EndsWith(SetupSuffix, StringComparison.OrdinalIgnoreCase)
            ? name[SetupPrefix.Length..^SetupSuffix.Length]
            : string.Empty;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public string Repository { get; } = repository;

    /// <summary>The newest release that is newer than <paramref name="current"/>, or null.</summary>
    /// <exception cref="HttpRequestException">GitHub could not be reached or refused the request.</exception>
    /// <exception cref="JsonException">The answer was not understood.</exception>
    public async Task<UpdateInfo?> FindNewerAsync(string current, CancellationToken cancellation = default)
    {
        using var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        client.Timeout = Timeout;
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"https://api.github.com/repos/{Repository}/releases?per_page=20"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("RDPManager-update-check", "1"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await client.SendAsync(request, cancellation).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellation).ConfigureAwait(false);
        return Newest(document.RootElement, current);
    }

    internal UpdateInfo? Newest(JsonElement releases, string current)
    {
        if (!AppVersion.TryParse(current, out var running))
        {
            return null; // a developer build
        }

        UpdateInfo? best = null;
        AppVersion? bestVersion = null;
        foreach (var release in releases.EnumerateArray())
        {
            if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean())
            {
                continue;
            }

            var isPrerelease = release.TryGetProperty("prerelease", out var pre) && pre.GetBoolean();
            if (isPrerelease && !running.IsPrerelease)
            {
                continue; // a release build is only offered releases
            }

            if (release.GetProperty("tag_name").GetString() is not { } tag || !AppVersion.TryParse(tag, out var version)
                || release.GetProperty("html_url").GetString() is not { } link || !IsOnGitHub(link, "releases/", out var page))
            {
                continue;
            }

            if (version.CompareTo(running) > 0 && (bestVersion is null || version.CompareTo(bestVersion) > 0))
            {
                bestVersion = version;
                best = new UpdateInfo(version.ToString(), page, FindSetup(release, tag, version));
            }
        }

        return best;
    }

    /// <summary>The setup of the release, only with a checksum and from this very release; otherwise the user gets the page.</summary>
    private UpdatePackage? FindSetup(JsonElement release, string tag, AppVersion version)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.TryGetProperty("name", out var name) && name.GetString() == SetupName(version.ToString())
                && asset.TryGetProperty("browser_download_url", out var link) && link.GetString() is { } address
                && IsOnGitHub(address, $"releases/download/{tag}/", out var uri)
                && asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) && bytes is > 0 and <= LargestSetup
                && asset.TryGetProperty("digest", out var digest) && digest.GetString() is { Length: 71 } sum
                && sum.StartsWith("sha256:", StringComparison.Ordinal) && sum[7..].All(char.IsAsciiHexDigit))
            {
                return new UpdatePackage(uri, bytes, sum[7..]);
            }
        }

        return null;
    }

    /// <summary>Only addresses of this repository on github.com are ever used.</summary>
    private bool IsOnGitHub(string link, string path, out Uri page)
    {
        page = null!;
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || !uri.AbsolutePath.StartsWith($"/{Repository}/{path}", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        page = uri;
        return true;
    }
}

/// <summary>"1.2.3" or "v1.2.3-preview": a release is newer than its previews.</summary>
internal sealed record AppVersion(Version Core, string? Prerelease) : IComparable<AppVersion>
{
    public bool IsPrerelease => Prerelease is not null;

    public static bool TryParse(string text, out AppVersion version)
    {
        version = null!;
        var value = text.Trim().TrimStart('v', 'V').Split('+')[0];
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        var core = dash < 0 ? value : value[..dash];
        if (!Version.TryParse(core, out var parsed) || parsed.Build < 0)
        {
            return false;
        }

        version = new AppVersion(parsed, dash < 0 ? null : value[(dash + 1)..]);
        return true;
    }

    public int CompareTo(AppVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var core = Core.CompareTo(other.Core);
        if (core != 0)
        {
            return core;
        }

        return (Prerelease, other.Prerelease) switch
        {
            (null, null) => 0,
            (null, _) => 1,
            (_, null) => -1,
            _ => string.CompareOrdinal(Prerelease, other.Prerelease),
        };
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Core}{(Prerelease is null ? string.Empty : "-" + Prerelease)}");
}
