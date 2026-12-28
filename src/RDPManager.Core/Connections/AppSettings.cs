namespace RDPManager.Core.Connections;

public enum AppTheme
{
    System = 0,
    Light = 1,
    Dark = 2,
}

public sealed record AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public AppTheme Theme { get; init; } = AppTheme.System;

    /// <summary>Top of the inheritance chain. Missing values fall back to <see cref="ConnectionSettings.SecureDefaults"/>.</summary>
    public ConnectionSettings Defaults { get; init; } = ConnectionSettings.SecureDefaults;

    public double LibraryPaneWidth { get; init; } = 280;

    /// <summary>
    /// Server certificates the user accepted with "Don't ask again", as "host#SHA-256 thumbprint" (lower case).
    /// A different certificate for the same host asks again.
    /// </summary>
    public IReadOnlyList<string> PinnedServerIdentities { get; init; } = [];

    /// <summary>
    /// The address each host name (lower case) last signed in at. Used only when the name can't be resolved, e.g. when
    /// an LLMNR/mDNS answer is missed; the server's identity is checked as usual.
    /// </summary>
    public IReadOnlyDictionary<string, string> LastKnownAddresses { get; init; } = new Dictionary<string, string>();

    public IReadOnlyDictionary<Guid, DateTimeOffset> LastConnected { get; init; } = new Dictionary<Guid, DateTimeOffset>();

    public IReadOnlyList<Guid> ExpandedFolders { get; init; } = [];

    public bool ReopenTabs { get; init; } = true;

    public IReadOnlyList<Guid> OpenTabs { get; init; } = [];

    public bool SideBySide { get; init; }

    public bool CheckForUpdates { get; init; } = true;

    public DateTimeOffset? LastUpdateCheck { get; init; }

    public CyberArkSettings CyberArk { get; init; } = new();

    public ConnectionSettings EffectiveDefaults => Defaults.InheritFrom(ConnectionSettings.SecureDefaults);
}

/// <summary>How CyberArk lets a session in.</summary>
public enum CyberArkRoute
{
    /// <summary>Secure Infrastructure Access: the gateway &lt;tenant&gt;.rdp.cyberark.cloud, over HTTPS (docs/CYBERARK.md §5).</summary>
    InfrastructureAccess = 0,

    /// <summary>Privileged Session Manager: jump servers in the company's network (docs/CYBERARK.md §6).</summary>
    SessionManager = 1,
}

/// <summary>Where and as whom to sign in to CyberArk. Only names: tokens live in memory, passwords never reach the app.</summary>
public sealed record CyberArkSettings
{
    public const string DefaultConnectionComponent = "PSM-RDP";

    /// <summary>The switch in the settings. Without it nothing of CyberArk is shown. Not set yet: on when there is a tenant.</summary>
    public bool? Enabled { get; init; }

    public string? Tenant { get; init; }

    /// <summary>The Identity address, only when the tenant's can't be looked up (https://abc1234.id.cyberark.cloud).</summary>
    public string? IdentityUrl { get; init; }

    public string? UserName { get; init; }

    public CyberArkRoute Route { get; init; } = CyberArkRoute.InfrastructureAccess;

    /// <summary>The PSM connection component used to connect (only with <see cref="CyberArkRoute.SessionManager"/>).</summary>
    public string ConnectionComponent { get; init; } = DefaultConnectionComponent;
}
