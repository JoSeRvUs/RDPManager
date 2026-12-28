using Xunit;

namespace RDPManager.Integrations.CyberArk.Tests;

public sealed class CyberArkClientTests
{
    private const string User = "anna.berg@company.example";

    private static readonly Func<CancellationToken, Task<string?>> NoPin = _ => Task.FromResult<string?>(null);

    private static CyberArkClient Client(SimulatedCyberArk cyberArk, string tenant = "contoso") =>
        new(CyberArkTenant.Parse(tenant)!, cyberArk, pollInterval: TimeSpan.FromMilliseconds(1));

    private static async Task<CyberArkClient> SignedInAsync(SimulatedCyberArk cyberArk)
    {
        var client = Client(cyberArk);
        var signIn = await client.StartSignInAsync(User, CancellationToken.None);
        await client.CompleteSignInAsync(signIn, NoPin, CancellationToken.None);
        return client;
    }

    [Fact]
    public async Task Browser_sign_in_finds_the_tenant_opens_CyberArks_page_and_waits_for_it()
    {
        var cyberArk = new SimulatedCyberArk { PendingPolls = 3 };
        using var client = Client(cyberArk);

        var signIn = await client.StartSignInAsync(User, CancellationToken.None);
        Assert.Equal(SimulatedCyberArk.BrowserPage, signIn.Address.AbsoluteUri);
        Assert.False(client.IsSignedIn);

        await client.CompleteSignInAsync(signIn, NoPin, CancellationToken.None);
        Assert.True(client.IsSignedIn);
        Assert.Equal(User, client.SignedInUser);
        Assert.Equal(4, cyberArk.Polls);

        // The sign-in session's cookie went back with the status questions; nothing was sent outside CyberArk.
        Assert.All(cyberArk.Requests.Where(r => r.Uri.AbsolutePath == "/Security/OobAuthStatus"), r => Assert.Contains("sessionCookie=abc", r.Cookie));
        Assert.All(cyberArk.Requests, r => Assert.EndsWith(".cyberark.cloud", r.Uri.Host, StringComparison.Ordinal));
        Assert.All(cyberArk.Requests, r => Assert.Equal("https", r.Uri.Scheme));
        Assert.DoesNotContain(cyberArk.Requests, r => r.Body.Contains("password", StringComparison.OrdinalIgnoreCase));
        var start = cyberArk.Requests.Single(r => r.Uri.AbsolutePath == "/Security/StartAuthentication");
        Assert.Contains("\"PlatformTokenResponse\":true", start.Body);
    }

    [Fact]
    public async Task An_account_without_browser_sign_in_is_refused_instead_of_asking_for_a_password()
    {
        var cyberArk = new SimulatedCyberArk { BrowserSignIn = false };
        using var client = Client(cyberArk);

        var refused = await Assert.ThrowsAsync<CyberArkException>(() => client.StartSignInAsync(User, CancellationToken.None));

        Assert.Equal(CyberArkProblem.BrowserSignInNotAvailable, refused.Problem);
        Assert.DoesNotContain(cyberArk.Requests, r => r.Uri.AbsolutePath == "/Security/AdvanceAuthentication");
    }

    [Fact]
    public async Task The_PIN_the_browser_shows_completes_the_sign_in_and_a_wrong_one_does_not()
    {
        var cyberArk = new SimulatedCyberArk { PinRequired = true };
        using var client = Client(cyberArk);

        var signIn = await client.StartSignInAsync(User, CancellationToken.None);
        var wrong = await Assert.ThrowsAsync<CyberArkException>(() =>
            client.CompleteSignInAsync(signIn, _ => Task.FromResult<string?>("000000"), CancellationToken.None));
        Assert.Equal(CyberArkProblem.SignInFailed, wrong.Problem);
        Assert.False(client.IsSignedIn);

        signIn = await client.StartSignInAsync(User, CancellationToken.None);
        await client.CompleteSignInAsync(signIn, _ => Task.FromResult<string?>(cyberArk.Pin), CancellationToken.None);
        Assert.True(client.IsSignedIn);
        Assert.Equal(0, cyberArk.Polls); // the PIN step replaces waiting
    }

    [Fact]
    public async Task A_browser_that_signed_in_someone_else_is_not_accepted()
    {
        // Someone else's started sign-in, completed by our user (the device-code phishing pattern), or the wrong account.
        var cyberArk = new SimulatedCyberArk { SignedInUser = "mallory@elsewhere.example" };
        using var client = Client(cyberArk);

        var signIn = await client.StartSignInAsync(User, CancellationToken.None);
        var refused = await Assert.ThrowsAsync<CyberArkException>(() => client.CompleteSignInAsync(signIn, NoPin, CancellationToken.None));

        Assert.Equal(CyberArkProblem.SignInFailed, refused.Problem);
        Assert.Contains("mallory@elsewhere.example", refused.Message);
        Assert.False(client.IsSignedIn);
    }

    [Fact]
    public async Task Cancelling_the_wait_ends_the_sign_in()
    {
        var cyberArk = new SimulatedCyberArk { PendingPolls = int.MaxValue };
        using var client = Client(cyberArk);
        var signIn = await client.StartSignInAsync(User, CancellationToken.None);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var cancelled = await Assert.ThrowsAsync<CyberArkException>(() => client.CompleteSignInAsync(signIn, NoPin, cancel.Token));

        Assert.Equal(CyberArkProblem.SignInCancelled, cancelled.Problem);
        Assert.False(client.IsSignedIn);
        Assert.Contains(cyberArk.Requests, r => r.Uri.AbsolutePath == "/Security/CleanupAuthentication");
    }

    [Fact]
    public async Task The_sign_in_follows_the_users_pod_but_only_within_CyberArks_cloud()
    {
        var cyberArk = new SimulatedCyberArk { PodFqdn = "xyz9876.id.cyberark.cloud" };
        using (var client = Client(cyberArk))
        {
            var signIn = await client.StartSignInAsync(User, CancellationToken.None);
            await client.CompleteSignInAsync(signIn, NoPin, CancellationToken.None);
            Assert.True(client.IsSignedIn);
            Assert.Contains(cyberArk.Requests, r => r.Uri.Host == "xyz9876.id.cyberark.cloud" && r.Uri.AbsolutePath == "/Security/OobAuthStatus");
        }

        var hostile = new SimulatedCyberArk { PodFqdn = "id.attacker.example" };
        using var other = Client(hostile);
        var refused = await Assert.ThrowsAsync<CyberArkException>(() => other.StartSignInAsync(User, CancellationToken.None));
        Assert.Equal(CyberArkProblem.NotAllowedHost, refused.Problem);
        Assert.DoesNotContain(hostile.Requests, r => r.Uri.Host.Contains("attacker", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_tenant_lookup_pointing_outside_CyberArk_is_refused()
    {
        var cyberArk = new SimulatedCyberArk { DiscoveredIdentity = "https://login.attacker.example" };
        using var client = Client(cyberArk);

        var refused = await Assert.ThrowsAsync<CyberArkException>(() => client.StartSignInAsync(User, CancellationToken.None));

        Assert.Equal(CyberArkProblem.NotAllowedHost, refused.Problem);
        Assert.DoesNotContain(cyberArk.Requests, r => r.Uri.Host.Contains("attacker", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Accounts_come_from_every_page_with_the_users_token()
    {
        var cyberArk = new SimulatedCyberArk { AccountCount = 5, AccountPageSize = 2 };
        using var client = await SignedInAsync(cyberArk);

        var accounts = await client.GetAccountsAsync(CancellationToken.None);

        Assert.Equal(5, accounts.Count);
        Assert.Equal("admin on srv0.corp.local", accounts[0].DisplayName);
        Assert.Equal("Servers-T0", accounts[1].SafeName);
        Assert.All(cyberArk.Requests.Where(r => r.Uri.Host == SimulatedCyberArk.PrivilegeCloudHost), r => Assert.Equal($"Bearer {cyberArk.CurrentToken}", r.Authorization));
    }

    [Theory]
    [InlineData("WinDomain", true)]
    [InlineData("WIN-DOM-StandardAccounts", true)]
    [InlineData("UnixLDAP", true)]
    [InlineData("WinServerLocal", false)]
    [InlineData("WIN-LOC-RandomAdmins", false)]
    [InlineData(null, false)]
    public void An_account_of_a_domain_is_known_by_its_platform(string? platform, bool isDomain)
    {
        var account = new CyberArkAccount("12_1", "x", "corp.local", "adm-berg", "Admins", platform);
        Assert.Equal(isDomain, account.IsDomainAccount);
        Assert.True((account with { Computers = ["app01"] }).IsDomainAccount);
    }

    [Theory]
    [InlineData("""{"remoteMachines":"app01.corp.local; app02.corp.local","accessRestrictedToRemoteMachines":true}""", 2)]
    [InlineData("""{"remoteMachines":["app01.corp.local"]}""", 1)]
    [InlineData("""{"remoteMachines":null}""", 0)]
    [InlineData("{}", 0)]
    [InlineData("null", 0)]
    public async Task The_computers_of_an_account_are_read(string remoteMachines, int count)
    {
        var cyberArk = new SimulatedCyberArk { AccountCount = 1, RemoteMachinesAccess = remoteMachines };
        using var client = await SignedInAsync(cyberArk);

        var account = Assert.Single(await client.GetAccountsAsync(CancellationToken.None));

        Assert.Equal(count switch { 2 => ["app01.corp.local", "app02.corp.local"], 1 => ["app01.corp.local"], _ => Array.Empty<string>() }, account.Computers);
    }

    [Fact]
    public async Task PSM_connect_returns_the_server_and_the_one_time_ticket()
    {
        var cyberArk = new SimulatedCyberArk();
        using var client = await SignedInAsync(cyberArk);

        var connection = await client.ConnectAsync("12_0", "PSM-RDP", null, CancellationToken.None);

        Assert.Equal("psm.corp.local", connection.Server);
        Assert.Equal(3389, connection.Port);
        Assert.Equal("PSM@7f1c2a", connection.StartProgram);
        Assert.DoesNotContain("PSM@", connection.ToString(), StringComparison.Ordinal);
        var request = cyberArk.Requests.Last();
        Assert.Equal("/PasswordVault/API/Accounts/12_0/PSMConnect", request.Uri.AbsolutePath);
        Assert.Contains("\"ConnectionComponent\":\"PSM-RDP\"", request.Body);
    }

    [Fact]
    public async Task A_required_reason_is_reported_and_then_sent()
    {
        var cyberArk = new SimulatedCyberArk { ReasonRequired = true };
        using var client = await SignedInAsync(cyberArk);

        var needed = await Assert.ThrowsAsync<CyberArkException>(() => client.ConnectAsync("12_0", "PSM-RDP", null, CancellationToken.None));
        Assert.Equal(CyberArkProblem.ReasonRequired, needed.Problem);
        Assert.Equal("PASWS255E", needed.ErrorCode);

        await client.ConnectAsync("12_0", "PSM-RDP", "Patch night INC-4711", CancellationToken.None);
        Assert.Equal("Patch night INC-4711", cyberArk.LastReason);
    }

    [Fact]
    public async Task The_web_gateway_only_method_is_explained()
    {
        var cyberArk = new SimulatedCyberArk { Html5Only = true };
        using var client = await SignedInAsync(cyberArk);

        var refused = await Assert.ThrowsAsync<CyberArkException>(() => client.ConnectAsync("12_0", "PSM-RDP", null, CancellationToken.None));

        Assert.Contains("RDP file", refused.Message);
    }

    [Fact]
    public async Task A_token_about_to_run_out_is_renewed_and_the_refresh_token_rotates()
    {
        var cyberArk = new SimulatedCyberArk { TokenLifetime = TimeSpan.FromMinutes(1) };
        using var client = await SignedInAsync(cyberArk);
        var first = cyberArk.CurrentToken;

        await client.GetAccountsAsync(CancellationToken.None);
        await client.GetAccountsAsync(CancellationToken.None);

        Assert.True(cyberArk.Refreshes >= 2);
        Assert.NotEqual(first, cyberArk.CurrentToken);
        Assert.True(client.IsSignedIn);
    }

    [Fact]
    public async Task A_refused_token_is_renewed_once_and_when_that_fails_the_user_is_signed_out()
    {
        var cyberArk = new SimulatedCyberArk { RejectNextApiCall = true };
        using var client = await SignedInAsync(cyberArk);

        await client.GetAccountsAsync(CancellationToken.None); // 401, renewed, retried
        Assert.Equal(1, cyberArk.Refreshes);

        var signedOut = false;
        client.SignedOut += (_, _) => signedOut = true;
        cyberArk.RejectNextApiCall = true;
        cyberArk.RefreshWorks = false;
        var ended = await Assert.ThrowsAsync<CyberArkException>(() => client.GetAccountsAsync(CancellationToken.None));

        Assert.Equal(CyberArkProblem.SignInRequired, ended.Problem);
        Assert.True(signedOut);
        Assert.False(client.IsSignedIn);
    }

    [Fact]
    public async Task Signing_out_ends_the_session_at_CyberArk_and_forgets_the_token()
    {
        var cyberArk = new SimulatedCyberArk();
        using var client = await SignedInAsync(cyberArk);

        await client.SignOutAsync();

        Assert.True(cyberArk.LoggedOut);
        Assert.False(client.IsSignedIn);
        var refused = await Assert.ThrowsAsync<CyberArkException>(() => client.GetAccountsAsync(CancellationToken.None));
        Assert.Equal(CyberArkProblem.SignInRequired, refused.Problem);
    }

    [Theory]
    [InlineData("contoso", "contoso")]
    [InlineData("Contoso.cyberark.cloud", "contoso")]
    [InlineData("https://contoso.cyberark.cloud/privilegecloud/", "contoso")]
    [InlineData("https://contoso.privilegecloud.cyberark.cloud/PasswordVault/v10", "contoso")]
    [InlineData("contoso.example.com", null)]
    [InlineData("http://contoso.cyberark.cloud", null)]
    [InlineData("abc1234.id.cyberark.cloud", null)]
    [InlineData("evil.cyberark.cloud.attacker.example", null)]
    [InlineData("", null)]
    public void Tenants_are_read_from_what_people_type(string typed, string? subdomain) =>
        Assert.Equal(subdomain, CyberArkTenant.Parse(typed)?.Subdomain);

    [Fact]
    public void Only_the_tenants_CyberArk_hosts_are_allowed()
    {
        var tenant = CyberArkTenant.Parse("contoso")!;
        Assert.True(tenant.IsAllowedHost(new Uri("https://abc1234.id.cyberark.cloud/Security/StartAuthentication")));
        Assert.True(tenant.IsAllowedHost(new Uri("https://contoso.privilegecloud.cyberark.cloud/PasswordVault/API/Accounts")));
        Assert.True(tenant.IsAllowedHost(new Uri("https://platform-discovery.cyberark.cloud/api/identity-endpoint/contoso")));
        Assert.True(tenant.IsAllowedHost(new Uri("https://contoso.dpa.cyberark.cloud/api/adb/sso/acquire")));
        Assert.False(tenant.IsAllowedHost(new Uri("https://fabrikam.dpa.cyberark.cloud/api/adb/sso/acquire")));
        Assert.False(tenant.IsAllowedHost(new Uri("https://fabrikam.privilegecloud.cyberark.cloud/PasswordVault/API/Accounts")));
        Assert.False(tenant.IsAllowedHost(new Uri("http://abc1234.id.cyberark.cloud/")));
        Assert.False(tenant.IsAllowedHost(new Uri("https://abc1234.id.cyberark.cloud:8443/")));
        Assert.False(tenant.IsAllowedHost(new Uri("https://id.cyberark.cloud.attacker.example/")));
    }

    [Fact]
    public void The_PSM_file_is_read_with_an_IPv6_or_a_port()
    {
        Assert.Equal(("psm1", 3390), Pair(PsmConnection.Parse("full address:s:psm1:3390\nalternate shell:s:PSM@1\n")));
        Assert.Equal(("fd00::1", 3389), Pair(PsmConnection.Parse("full address:s:[fd00::1]\nalternate shell:s:PSM@1\n")));
        Assert.Equal(("psm1", 4000), Pair(PsmConnection.Parse("full address:s:psm1\nserver port:i:4000\nalternate shell:s:PSM@1\n")));
        Assert.Null(PsmConnection.Parse("full address:s:psm1\n"));

        static (string, int)? Pair(PsmConnection? c) => c is null ? null : (c.Server, c.Port);
    }
}
