namespace RDPManager.Core.Connections;

/// <summary>
/// The CyberArk account a connection signs in with. Names only: the password stays in CyberArk's vault and never
/// reaches the app. Without an <see cref="AccountId"/> CyberArk creates a temporary account (zero standing privileges).
/// </summary>
public sealed record CyberArkAccess
{
    /// <summary>Explicitly not through CyberArk, although the folder says so.</summary>
    public static CyberArkAccess NotUsed { get; } = new() { IsUsed = false };

    /// <summary>False with an account: switched off, and the account is remembered for switching on again.</summary>
    public bool IsUsed { get; init; } = true;

    /// <summary>CyberArk's number of the account, "safe_account" (for example 12_3).</summary>
    public string? AccountId { get; init; }

    public string? UserName { get; init; }

    /// <summary>The account's address in the vault: the domain of a domain account, or the one computer it belongs to.</summary>
    public string? Domain { get; init; }

    /// <summary>CyberArk's name of the network the computer is in, where the company uses several.</summary>
    public string? Network { get; init; }

    /// <summary>
    /// The domain to sign in with on <paramref name="host"/>; null when the account belongs to that computer itself. The
    /// vault doesn't say which kind an account is, but an account of another address can only be one of a domain.
    /// </summary>
    public string? DomainFor(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return string.IsNullOrEmpty(Domain) || IsSameComputer(Domain, host) ? null : Domain;
    }

    /// <summary>"srv1" and "srv1.corp.local" are the same computer.</summary>
    public static bool IsSameComputer(string one, string other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);
        return string.Equals(one, other, StringComparison.OrdinalIgnoreCase) || IsShort(one, other) || IsShort(other, one);

        static bool IsShort(string name, string fullName) =>
            name.Length > 0 && !name.Contains('.', StringComparison.Ordinal) && fullName.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => string.IsNullOrEmpty(UserName) ? "Temporary account"
        : string.IsNullOrEmpty(Domain) || UserName.Contains('@', StringComparison.Ordinal) ? UserName
        : $"{UserName}@{Domain}";

    /// <summary>The same for one computer: an account of the computer itself needs no "@computer".</summary>
    public string DisplayNameOn(string host) => !string.IsNullOrEmpty(UserName) && DomainFor(host) is null ? UserName : DisplayName;
}
