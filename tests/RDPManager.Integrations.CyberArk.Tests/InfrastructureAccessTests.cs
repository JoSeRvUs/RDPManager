using System.Net;
using System.Text.Json;
using Xunit;

namespace RDPManager.Integrations.CyberArk.Tests;

/// <summary>Secure Infrastructure Access: what is asked, what comes back, and what is refused.</summary>
public sealed class InfrastructureAccessTests
{
    private static readonly InfrastructureAccessTarget Target = new("app01.corp.local", "12_9", "adm-berg", "corp.local", null);

    private static async Task<CyberArkClient> SignedInAsync(SimulatedCyberArk cyberArk)
    {
        var client = new CyberArkClient(CyberArkTenant.Parse("contoso")!, cyberArk, pollInterval: TimeSpan.FromMilliseconds(1));
        var signIn = await client.StartSignInAsync("anna.berg@company.example", CancellationToken.None);
        await client.CompleteSignInAsync(signIn, _ => Task.FromResult<string?>(null), CancellationToken.None);
        return client;
    }

    [Fact]
    public async Task The_connection_comes_from_the_tenants_service_with_the_users_token()
    {
        var cyberArk = new SimulatedCyberArk();
        using var client = await SignedInAsync(cyberArk);
        var connection = await client.ConnectAsync(Target with { Network = "Vienna DC" }, CancellationToken.None);

        Assert.Equal(("contoso.rdp.cyberark.cloud", 3389), (connection.Server, connection.Port));
        Assert.Equal(("contoso.rdp.cyberark.cloud", 443), (connection.GatewayHost, connection.GatewayPort));
        Assert.Equal("secureaccess", connection.GatewayToken);
        Assert.Equal(" /sso eyJ.user /sso_type rdp_file", connection.StartProgram); // exactly as sent
        Assert.Equal("secureaccess /i anna.berg@company.example /s contoso /d corp.local /a app01.corp.local /n Vienna DC /u adm-berg /v 12_9", connection.UserName);
        Assert.DoesNotContain("eyJ", connection.ToString(), StringComparison.Ordinal);

        var request = cyberArk.Requests[^1];
        Assert.Equal(("https", SimulatedCyberArk.InfrastructureAccessHost), (request.Uri.Scheme, request.Uri.Host));
        Assert.Equal($"Bearer {cyberArk.CurrentToken}", request.Authorization);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("extended", body.RootElement.GetProperty("token_response_format").GetString());
        var parameters = body.RootElement.GetProperty("token_parameters").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
        Assert.Equal(
            new Dictionary<string, string?> { ["targetAddress"] = "app01.corp.local", ["targetDomain"] = "corp.local", ["targetUser"] = "adm-berg", ["vaultedAccountID"] = "12_9" },
            parameters);
    }

    [Fact]
    public async Task Without_an_account_only_the_computer_is_sent()
    {
        var cyberArk = new SimulatedCyberArk();
        using var client = await SignedInAsync(cyberArk);
        await client.ConnectAsync(new InfrastructureAccessTarget("app01", null, null, null, null), CancellationToken.None);
        using var body = JsonDocument.Parse(cyberArk.Requests[^1].Body);
        Assert.Equal(["targetAddress"], body.RootElement.GetProperty("token_parameters").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task A_refusal_keeps_CyberArks_words_and_code()
    {
        var cyberArk = new SimulatedCyberArk { AccessRefusal = (HttpStatusCode.Forbidden, """{"code":"DPA_AUTHORIZATION","description":"No policy allows this."}""") };
        using var client = await SignedInAsync(cyberArk);
        var refused = await Assert.ThrowsAsync<CyberArkException>(() => client.ConnectAsync(Target, CancellationToken.None));
        Assert.Equal(CyberArkProblem.NotEntitled, refused.Problem);
        Assert.Contains("No policy allows this", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_that_leads_elsewhere_is_refused()
    {
        var cyberArk = new SimulatedCyberArk { Gateway = "gateway.attacker.example" };
        using var client = await SignedInAsync(cyberArk);
        var refused = await Assert.ThrowsAsync<CyberArkException>(() => client.ConnectAsync(Target, CancellationToken.None));
        Assert.Equal(CyberArkProblem.Failed, refused.Problem);
        Assert.DoesNotContain("eyJ", refused.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("WinDomain", "corp.local", "adm@corp.local")]
    [InlineData("Contoso-LDAP-T1", "corp.local", "adm@corp.local")]
    [InlineData("WinServerLocal", "srv1", "adm on srv1")]
    [InlineData(null, "srv1", "adm on srv1")]
    public void An_account_says_where_it_belongs(string? platform, string address, string expected) =>
        Assert.Equal(expected, new CyberArkAccount("12_1", "x", address, "adm", "Safe", platform).DisplayName);

    [Theory]
    [InlineData("contoso.rdp.cyberark.cloud", true)]
    [InlineData("CONTOSO.rdp.cyberark.cloud", true)]
    [InlineData("rdp.cyberark.cloud", false)]
    [InlineData("a.b.rdp.cyberark.cloud", false)]
    [InlineData("contoso.rdp.cyberark.cloud.attacker.example", false)]
    [InlineData("contoso-rdp.cyberark.cloud", false)]
    [InlineData("", false)]
    public void Only_gateways_of_CyberArks_cloud_count(string host, bool expected) =>
        Assert.Equal(expected, CyberArkTenant.IsGatewayHost(host));

    [Theory]
    [InlineData("full address:s:evil.example\nusername:s:secureaccess /i a /s b /a c\ngatewayhostname:s:contoso.rdp.cyberark.cloud\ngatewayaccesstoken:s:t")]
    [InlineData("full address:s:contoso.rdp.cyberark.cloud\nusername:s:secureaccess /i a /s b /a c\ngatewayhostname:s:evil.example\ngatewayaccesstoken:s:t")]
    [InlineData("full address:s:contoso.rdp.cyberark.cloud\nusername:s:secureaccess /i a /s b /a c\ngatewayhostname:s:contoso.rdp.cyberark.cloud")]
    [InlineData("full address:s:contoso.rdp.cyberark.cloud\nusername:s:anna\ngatewayhostname:s:contoso.rdp.cyberark.cloud\ngatewayaccesstoken:s:t")]
    [InlineData("full address:s:srv")]
    [InlineData("")]
    public void Other_files_are_not_taken_for_CyberArks(string file) => Assert.Null(InfrastructureAccessConnection.Parse(file));

    [Fact]
    public void The_name_tells_the_computer_the_account_and_the_network()
    {
        var name = SecureAccessName.Parse("secureaccess /i anna@company.example /s contoso /d corp.local /a app01 /n Vienna DC 2 /u adm /v 12_9")!;
        Assert.Equal(("anna@company.example", "contoso", "corp.local"), (name.User, name.Tenant, name.Domain));
        Assert.Equal(("app01", "Vienna DC 2", "adm", "12_9"), (name.Computer, name.Network, name.Account, name.AccountId));
        Assert.Null(SecureAccessName.Parse(@"CORP\anna"));
        Assert.Null(SecureAccessName.Parse("secureaccess /i anna /s contoso"));
    }

    [Theory]
    [InlineData("secureaccess /i a /a app01 /u adm", "Vienna", "secureaccess /i a /a app01 /n Vienna /u adm")]
    [InlineData("secureaccess /i a /a app01", "Vienna", "secureaccess /i a /a app01 /n Vienna")]
    [InlineData("secureaccess /i a /a app01 /n Graz", "Vienna", "secureaccess /i a /a app01 /n Graz")]
    [InlineData("secureaccess /i a /a app01", " ", "secureaccess /i a /a app01")]
    public void The_network_is_added_where_CyberArk_left_it_out(string name, string network, string expected) =>
        Assert.Equal(expected, SecureAccessName.WithNetwork(name, network));
}
