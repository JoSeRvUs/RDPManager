namespace RDPManager.Core.Connections;

/// <summary>
/// Connection options that can be set on app defaults, folders and connections.
/// Every value is nullable: <c>null</c> means "inherit from the parent level".
/// </summary>
public sealed record ConnectionSettings
{
    public static ConnectionSettings Empty { get; } = new();

    /// <summary>The built-in defaults: secure, with device redirection off (SECURITY.md §2).</summary>
    public static ConnectionSettings SecureDefaults { get; } = new()
    {
        RedirectClipboard = true,
        RedirectPrinters = false,
        RedirectSmartCards = false,
        RedirectAudioPlayback = true,
        RedirectMicrophone = false,
        ConnectToConsole = false,
        UseAllMonitors = false,
        WindowsKeysInSession = true,
        ServerAuthentication = ServerAuthenticationMode.Warn,
        Performance = PerformanceProfile.Auto,
    };

    public bool? RedirectClipboard { get; init; }
    public bool? RedirectPrinters { get; init; }
    public bool? RedirectSmartCards { get; init; }
    public bool? RedirectAudioPlayback { get; init; }
    public bool? RedirectMicrophone { get; init; }

    public bool? ConnectToConsole { get; init; }

    public bool? UseAllMonitors { get; init; }

    public bool? WindowsKeysInSession { get; init; }

    public ServerAuthenticationMode? ServerAuthentication { get; init; }

    public PerformanceProfile? Performance { get; init; }

    /// <summary>RD Gateway host name. Empty string means "explicitly no gateway" (overrides a parent gateway).</summary>
    public string? GatewayHost { get; init; }
    public int? GatewayPort { get; init; }

    /// <summary>Connect through CyberArk with this account; <see cref="CyberArkAccess.NotUsed"/> overrides a parent's.</summary>
    public CyberArkAccess? CyberArk { get; init; }

    /// <summary>
    /// Returns a copy in which every unset value is taken from <paramref name="parent"/>.
    /// Apply from the top down: app defaults, then folders, then the connection.
    /// </summary>
    public ConnectionSettings InheritFrom(ConnectionSettings parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return new ConnectionSettings
        {
            RedirectClipboard = RedirectClipboard ?? parent.RedirectClipboard,
            RedirectPrinters = RedirectPrinters ?? parent.RedirectPrinters,
            RedirectSmartCards = RedirectSmartCards ?? parent.RedirectSmartCards,
            RedirectAudioPlayback = RedirectAudioPlayback ?? parent.RedirectAudioPlayback,
            RedirectMicrophone = RedirectMicrophone ?? parent.RedirectMicrophone,
            ConnectToConsole = ConnectToConsole ?? parent.ConnectToConsole,
            UseAllMonitors = UseAllMonitors ?? parent.UseAllMonitors,
            WindowsKeysInSession = WindowsKeysInSession ?? parent.WindowsKeysInSession,
            ServerAuthentication = ServerAuthentication ?? parent.ServerAuthentication,
            Performance = Performance ?? parent.Performance,
            GatewayHost = GatewayHost ?? parent.GatewayHost,
            GatewayPort = GatewayPort ?? parent.GatewayPort,
            CyberArk = CyberArk ?? parent.CyberArk,
        };
    }
}

/// <summary>How the client treats the RDP server's identity. There is intentionally no "off" mode (SECURITY.md §2).</summary>
public enum ServerAuthenticationMode
{
    Warn = 0,

    Require = 1,
}

public enum PerformanceProfile
{
    Auto = 0,

    Lan = 1,

    Wan = 2,
}
