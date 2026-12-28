using Microsoft.Win32;
using RDPManager.Core.Connections;

namespace RDPManager.Desktop.Services;

/// <summary>
/// CyberArk settings IT can set for everyone: <c>HKLM\SOFTWARE\Policies\RDPManager</c> (or HKCU) with the strings
/// <c>CyberArkTenant</c>, <c>CyberArkIdentityUrl</c>, <c>CyberArkRoute</c> (SIA or PSM) and
/// <c>CyberArkConnectionComponent</c>.
/// </summary>
public sealed record CyberArkPolicy(string? Tenant, string? IdentityUrl, string? ConnectionComponent, CyberArkRoute? Route = null)
{
    public const string KeyPath = @"SOFTWARE\Policies\RDPManager";

    public static CyberArkPolicy None { get; } = new(null, null, null);

    internal static CyberArkRoute? RouteOf(string? text) => text?.ToUpperInvariant() switch
    {
        "SIA" => CyberArkRoute.InfrastructureAccess,
        "PSM" => CyberArkRoute.SessionManager,
        _ => null,
    };

    public static CyberArkPolicy Read()
    {
        try
        {
            return new CyberArkPolicy(Value("CyberArkTenant"), Value("CyberArkIdentityUrl"), Value("CyberArkConnectionComponent"), RouteOf(Value("CyberArkRoute")));
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return None;
        }

        // The machine's policy wins over the user's.
        static string? Value(string name) =>
            Text(Registry.LocalMachine, name) ?? Text(Registry.CurrentUser, name);

        static string? Text(RegistryKey root, string name)
        {
            using var key = root.OpenSubKey(KeyPath);
            return key?.GetValue(name) is string { Length: > 0 } value ? value.Trim() : null;
        }
    }
}
