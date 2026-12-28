namespace RDPManager.Core.Connections;

public sealed record ConnectionEntry
{
    public const int DefaultRdpPort = 3389;

    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required string Host { get; init; }
    public int Port { get; init; } = DefaultRdpPort;
    public Guid? FolderId { get; init; }

    /// <summary>User name pre-filled in the sign-in prompt. Only the name is kept, never a password.</summary>
    public string? UserName { get; init; }
    public string? Domain { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];
    public bool IsFavorite { get; init; }
    public ConnectionIcon Icon { get; init; } = ConnectionIcon.Desktop;

    /// <summary>Icon colour as #RRGGBB; null uses the theme colour.</summary>
    public string? IconColor { get; init; }
    public CredentialReference Credential { get; init; } = CredentialReference.AskUser;

    public ConnectionSettings Overrides { get; init; } = ConnectionSettings.Empty;

    public string DisplayAddress => Port == DefaultRdpPort ? Host : $"{Host}:{Port}";
}

/// <summary>A folder in the library tree. Identified by id (not by path) so renames are safe.</summary>
public sealed record Folder
{
    public required Guid Id { get; init; }
    public Guid? ParentId { get; init; }
    public required string Name { get; init; }
    public string? Color { get; init; }

    public ConnectionSettings Overrides { get; init; } = ConnectionSettings.Empty;
}
