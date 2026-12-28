namespace RDPManager.Integrations.CyberArk;

/// <summary>
/// The user's own CyberArk sign-in and what it allows. The token stays in memory and goes only to the tenant's CyberArk
/// hosts.
/// </summary>
public interface ICyberArkClient : IDisposable
{
    CyberArkTenant Tenant { get; }

    /// <summary>The signed-in user's name as CyberArk confirmed it; null when signed out.</summary>
    string? SignedInUser { get; }

    bool IsSignedIn { get; }

    /// <summary>The sign-in ended by itself (it could not be renewed, or CyberArk refused the token).</summary>
    event EventHandler? SignedOut;

    /// <summary>Starts a sign-in for <paramref name="userName"/>. Open <see cref="BrowserSignIn.Address"/> in the system browser,
    /// then <see cref="CompleteSignInAsync"/>.</summary>
    /// <exception cref="CyberArkException">CyberArk refused, or the account can't sign in through the browser.</exception>
    Task<BrowserSignIn> StartSignInAsync(string userName, CancellationToken cancellationToken);

    /// <summary>
    /// Waits until the user finished signing in in the browser (at most 5 minutes). Asks <paramref name="askPin"/> for
    /// the PIN the browser shows when CyberArk wants one; null cancels.
    /// </summary>
    Task CompleteSignInAsync(BrowserSignIn signIn, Func<CancellationToken, Task<string?>> askPin, CancellationToken cancellationToken);

    Task<IReadOnlyList<CyberArkAccount>> GetAccountsAsync(CancellationToken cancellationToken);

    /// <summary>Asks PSM for a connection to the account now. The ticket in it is valid for seconds: connect at once.</summary>
    /// <exception cref="CyberArkException">For example <see cref="CyberArkProblem.ReasonRequired"/>: ask and call again.</exception>
    Task<PsmConnection> ConnectAsync(string accountId, string connectionComponent, string? reason, CancellationToken cancellationToken);

    /// <summary>
    /// Asks Secure Infrastructure Access for a connection to a computer: the same file its portal offers for download,
    /// with a short-lived token. Connect at once.
    /// </summary>
    Task<InfrastructureAccessConnection> ConnectAsync(InfrastructureAccessTarget target, CancellationToken cancellationToken);

    Task SignOutAsync();
}

/// <summary>A started browser sign-in. <see cref="Address"/> is a one-time link: never logged.</summary>
public sealed record BrowserSignIn(Uri Address, string UserName)
{
    internal string LoginSessionId { get; init; } = string.Empty;

    internal string SessionId { get; init; } = string.Empty;

    internal bool PinRequired { get; init; }

    internal Uri IdentityUrl { get; init; } = null!;

    public override string ToString() => $"browser sign-in for {UserName}";
}

/// <summary>A privileged account the user may connect with. Never holds its password.</summary>
public sealed record CyberArkAccount(string Id, string Name, string Address, string? UserName, string SafeName, string? PlatformId)
{
    /// <summary>"admin on srv01.corp.local", "admin@corp.local" for a domain account, or the address alone.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(UserName) ? Address : IsDomainAccount ? $"{UserName}@{Address}" : $"{UserName} on {Address}";

    /// <summary>The computers CyberArk names for the account (its "remote machines"); empty when it names none.</summary>
    public IReadOnlyList<string> Computers { get; init; } = [];

    /// <summary>The account may be used on <see cref="Computers"/> only.</summary>
    public bool IsLimitedToComputers { get; init; }

    /// <summary>
    /// An account of a domain. The vault doesn't say so; it shows in the computers it names, or in the platform's name
    /// ("WinDomain", "WIN-DOM-Admins").
    /// </summary>
    public bool IsDomainAccount => Computers.Count > 0 || (PlatformId is { } platform
        && (platform.Contains("domain", StringComparison.OrdinalIgnoreCase) || platform.Contains("ldap", StringComparison.OrdinalIgnoreCase)
            || platform.Split(PlatformSeparators).Any(part => part.Equals("dom", StringComparison.OrdinalIgnoreCase) || part.Equals("ad", StringComparison.OrdinalIgnoreCase))));

    private static readonly char[] PlatformSeparators = ['-', '_', ' ', '.'];
}

public enum CyberArkProblem
{
    Unreachable,

    /// <summary>The address is not one of CyberArk's cloud hosts; nothing was sent.</summary>
    NotAllowedHost,

    /// <summary>The account must sign in with a password in the app, which the app never does.</summary>
    BrowserSignInNotAvailable,

    SignInCancelled,

    SignInFailed,

    SignInRequired,

    NotEntitled,

    ReasonRequired,

    /// <summary>The account needs a ticket from the ticketing system, or an approval.</summary>
    ApprovalRequired,

    Failed,
}

/// <summary>A CyberArk answer the user has to know about. The message is for people; tokens never appear in it.</summary>
public sealed class CyberArkException : Exception
{
    public CyberArkException(CyberArkProblem problem, string message, string? errorCode = null, string? correlationId = null, Exception? inner = null)
        : base(message, inner)
    {
        Problem = problem;
        ErrorCode = errorCode;
        CorrelationId = correlationId;
    }

    public CyberArkException()
        : this(CyberArkProblem.Failed, "CyberArk error")
    {
    }

    public CyberArkException(string message)
        : this(CyberArkProblem.Failed, message)
    {
    }

    public CyberArkException(string message, Exception innerException)
        : this(CyberArkProblem.Failed, message, inner: innerException)
    {
    }

    public CyberArkProblem Problem { get; }

    public string? ErrorCode { get; }

    public string? CorrelationId { get; }
}
