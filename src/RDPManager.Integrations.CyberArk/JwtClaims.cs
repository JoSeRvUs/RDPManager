using System.Text;
using System.Text.Json;

namespace RDPManager.Integrations.CyberArk;

/// <summary>CyberArk's platform discovery service, which knows each tenant's sign-in address.</summary>
internal static class PlatformDiscovery
{
    public static readonly Uri Base = new($"https://platform-discovery.{CyberArkTenant.CloudDomain}/");

    public static string Host => Base.Host;
}

/// <summary>
/// The few claims the app reads from CyberArk's token. It came straight from CyberArk over TLS and is only sent back there,
/// so the signature is CyberArk's to check.
/// </summary>
internal sealed record JwtClaims(string? UniqueName, string? TenantId, DateTimeOffset? Expires)
{
    public static JwtClaims Read(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2)
        {
            return new JwtClaims(null, null, null);
        }

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            var root = document.RootElement;
            return new JwtClaims(
                Text(root, "unique_name") ?? Text(root, "sub"),
                Text(root, "tenant_id"),
                root.TryGetProperty("exp", out var exp) && exp.TryGetInt64(out var seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
        {
            return new JwtClaims(null, null, null);
        }

        static string? Text(JsonElement root, string name) =>
            root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}
