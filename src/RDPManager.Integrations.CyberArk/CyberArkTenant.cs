namespace RDPManager.Integrations.CyberArk;

/// <summary>
/// The company's CyberArk tenant, from what the user or IT typed: "contoso", "contoso.cyberark.cloud" or the
/// address of the Privilege Cloud portal. Only hosts of CyberArk's cloud are ever contacted (see <see cref="IsAllowedHost"/>).
/// </summary>
public sealed record CyberArkTenant
{
    /// <summary>CyberArk's cloud domain. Every request goes to a host below it, over HTTPS.</summary>
    public const string CloudDomain = "cyberark.cloud";

    private CyberArkTenant(string subdomain, Uri? identityUrl)
    {
        Subdomain = subdomain;
        IdentityUrl = identityUrl;
    }

    public string Subdomain { get; }

    /// <summary>The Identity (sign-in) address when it was given (https://abc1234.id.cyberark.cloud); otherwise it is looked up.</summary>
    public Uri? IdentityUrl { get; }

    public Uri PrivilegeCloudApi => new($"https://{Subdomain}.privilegecloud.{CloudDomain}/PasswordVault/API/");

    /// <summary>Base of the Secure Infrastructure Access API (CyberArk's SDKs still call it by its old name, DPA).</summary>
    public Uri InfrastructureAccessApi => new($"https://{Subdomain}.dpa.{CloudDomain}/api/");

    /// <summary>A Remote Desktop gateway of CyberArk's cloud (contoso.rdp.cyberark.cloud). Connection files may name no other.</summary>
    public static bool IsGatewayHost(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        const string suffix = ".rdp." + CloudDomain;
        return host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && IsLabel(host[..^suffix.Length]);
    }

    public override string ToString() => Subdomain;

    /// <summary>Reads what was typed. Returns null when it is not a CyberArk cloud tenant.</summary>
    public static CyberArkTenant? Parse(string? text, string? identityUrl = null)
    {
        var value = text?.Trim().TrimEnd('/') ?? string.Empty;
        if (value.Length == 0)
        {
            return null;
        }

        string host;
        if (value.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            {
                return null;
            }

            host = uri.Host;
        }
        else
        {
            host = value.Split('/', 2)[0];
        }

        host = host.ToLowerInvariant();
        string subdomain;
        if (host.EndsWith("." + CloudDomain, StringComparison.Ordinal))
        {
            var labels = host[..^(CloudDomain.Length + 1)].Split('.');

            // contoso.cyberark.cloud, contoso.privilegecloud.cyberark.cloud; an Identity host (abc1234.id) names no subdomain.
            if (labels.Length > 2 || (labels.Length == 2 && labels[1] != "privilegecloud") || (labels.Length == 2 && labels[0].Length == 0))
            {
                return null;
            }

            subdomain = labels[0];
        }
        else if (!host.Contains('.', StringComparison.Ordinal))
        {
            subdomain = host;
        }
        else
        {
            return null; // not CyberArk's cloud
        }

        if (!IsLabel(subdomain))
        {
            return null;
        }

        Uri? identity = null;
        if (!string.IsNullOrWhiteSpace(identityUrl))
        {
            if (!Uri.TryCreate(identityUrl.Trim(), UriKind.Absolute, out identity) || !IsIdentityHost(identity))
            {
                return null;
            }

            identity = new Uri($"https://{identity.Host}/");
        }

        return new CyberArkTenant(subdomain, identity);
    }

    /// <summary>An Identity host of CyberArk's cloud (abc1234.id.cyberark.cloud), over HTTPS.</summary>
    public static bool IsIdentityHost(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort
            && uri.Host.EndsWith(".id." + CloudDomain, StringComparison.OrdinalIgnoreCase)
            && IsLabel(uri.Host[..^(".id.".Length + CloudDomain.Length)]);
    }

    /// <summary>The only hosts the app talks to for this tenant. A token is never sent anywhere else.</summary>
    public bool IsAllowedHost(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort)
        {
            return false;
        }

        var host = uri.Host;
        return IsIdentityHost(uri)
            || string.Equals(host, PrivilegeCloudApi.Host, StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, InfrastructureAccessApi.Host, StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, PlatformDiscovery.Host, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLabel(string label) =>
        label.Length is > 0 and <= 63 && label[0] != '-' && label[^1] != '-' && label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
}
