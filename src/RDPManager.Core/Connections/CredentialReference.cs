namespace RDPManager.Core.Connections;

/// <summary>Where the password of a connection comes from. The app never stores a password.</summary>
public enum CredentialSource
{
    Prompt = 0,

    /// <summary>The connection provider supplies authentication (for example a CyberArk PSM ticket).</summary>
    ProviderManaged = 2,
}

public sealed record CredentialReference(CredentialSource Source)
{
    public static CredentialReference AskUser { get; } = new(CredentialSource.Prompt);

    public static CredentialReference FromProvider { get; } = new(CredentialSource.ProviderManaged);
}
