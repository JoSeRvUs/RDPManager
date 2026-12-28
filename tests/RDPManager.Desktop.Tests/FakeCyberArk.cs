using RDPManager.Integrations.CyberArk;

namespace RDPManager.Desktop.Tests;

/// <summary>A CyberArk sign-in in memory: the accounts a test offers, and the tokens and PSM tickets it hands out.</summary>
internal sealed class FakeCyberArk : ICyberArkClient
{
    public CyberArkTenant Tenant { get; private set; } = CyberArkTenant.Parse("contoso")!;

    public string? SignedInUser { get; private set; }

    public bool IsSignedIn => SignedInUser is not null;

    public event EventHandler? SignedOut;

    public List<CyberArkAccount> Accounts { get; } =
    [
        new("12_1", "srv1-admin", "srv1.corp", "admin", "Servers-T1", "WinServerLocal"),
        new("12_2", "srv2-admin", "srv2.corp", "admin", "Servers-T1", "WinServerLocal"),
        new("12_3", "dc1-admin", "dc1.corp", "tier0", "Domain-T0", "WinServerLocal"),
    ];

    public bool ReasonRequired { get; set; }

    public string PsmServer { get; set; } = "psm.corp";

    public List<(string Account, string Component, string? Reason)> Connects { get; } = [];

    public int SignIns { get; private set; }

    public int SignOuts { get; private set; }

    public CyberArkException? NextConnectFailure { get; set; }

    public Task<BrowserSignIn> StartSignInAsync(string userName, CancellationToken cancellationToken) =>
        Task.FromResult(new BrowserSignIn(new Uri("https://abc1234.id.cyberark.cloud/s/one-time"), userName));

    public Task CompleteSignInAsync(BrowserSignIn signIn, Func<CancellationToken, Task<string?>> askPin, CancellationToken cancellationToken)
    {
        SignIns++;
        SignedInUser = signIn.UserName;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<CyberArkAccount>> GetAccountsAsync(CancellationToken cancellationToken) =>
        IsSignedIn
            ? Task.FromResult<IReadOnlyList<CyberArkAccount>>([.. Accounts])
            : Task.FromException<IReadOnlyList<CyberArkAccount>>(new CyberArkException(CyberArkProblem.SignInRequired, "Sign in."));

    public Task<PsmConnection> ConnectAsync(string accountId, string connectionComponent, string? reason, CancellationToken cancellationToken)
    {
        Connects.Add((accountId, connectionComponent, reason));
        if (!IsSignedIn)
        {
            return Task.FromException<PsmConnection>(new CyberArkException(CyberArkProblem.SignInRequired, "Sign in."));
        }

        if (NextConnectFailure is { } failure)
        {
            NextConnectFailure = null;
            return Task.FromException<PsmConnection>(failure);
        }

        if (ReasonRequired && string.IsNullOrEmpty(reason))
        {
            return Task.FromException<PsmConnection>(new CyberArkException(CyberArkProblem.ReasonRequired, "A reason is required.", "PASWS255E"));
        }

        return Task.FromResult(new PsmConnection(PsmServer, 3389, $"PSM@ticket{Connects.Count}", $"PSM@ticket{Connects.Count}"));
    }

    /// <summary>What the app asked Secure Infrastructure Access for.</summary>
    public List<InfrastructureAccessTarget> Targets { get; } = [];

    public Task<InfrastructureAccessConnection> ConnectAsync(InfrastructureAccessTarget target, CancellationToken cancellationToken)
    {
        Targets.Add(target);
        if (!IsSignedIn)
        {
            return Task.FromException<InfrastructureAccessConnection>(new CyberArkException(CyberArkProblem.SignInRequired, "Sign in."));
        }

        if (NextConnectFailure is { } failure)
        {
            NextConnectFailure = null;
            return Task.FromException<InfrastructureAccessConnection>(failure);
        }

        return Task.FromResult(InfrastructureAccessConnection.Parse(PortalFile(target, $"token{Targets.Count}"))!);
    }

    /// <summary>The file CyberArk's portal offers as a download.</summary>
    public static string PortalFile(InfrastructureAccessTarget target, string token, string gateway = "contoso.rdp.cyberark.cloud") =>
        $"""
        full address:s:{gateway}
        username:s:secureaccess /i anna.berg@company.example /s contoso{Switch('d', target.Domain)} /a {target.Computer}{Switch('n', target.Network)}{Switch('u', target.UserName)}{Switch('v', target.AccountId)}
        alternate shell:s:/sso {token}
        gatewayhostname:s:{gateway}:443
        gatewayusagemethod:i:1
        gatewaycredentialssource:i:5
        gatewayaccesstoken:s:gw-{token}
        enablecredsspsupport:i:0
        """;

    private static string Switch(char name, string? value) => value is null ? string.Empty : $" /{name} {value}";

    /// <summary>The sign-in ends by itself (it could not be renewed).</summary>
    public void Expire()
    {
        SignedInUser = null;
        SignedOut?.Invoke(this, EventArgs.Empty);
    }

    public Task SignOutAsync()
    {
        SignOuts++;
        SignedInUser = null;
        return Task.CompletedTask;
    }

    public void Dispose()
    {
    }
}
