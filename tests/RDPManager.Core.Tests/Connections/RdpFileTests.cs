using RDPManager.Core.Connections;
using Xunit;

namespace RDPManager.Core.Tests.Connections;

public sealed class RdpFileTests
{
    [Fact]
    public void FileSavedByWindows_BecomesAConnection()
    {
        var file = RdpFile.Parse(
            """
            screen mode id:i:2
            use multimon:i:1
            audiomode:i:2
            full address:s:srv01.corp:3390
            username:s:CORP\anna
            redirectclipboard:i:0
            authentication level:i:1
            gatewayhostname:s:gw.corp:8443
            gatewayusagemethod:i:1
            administrative session:i:1
            password 51:b:01000000D08C9DDF
            something new:s:with:colons
            """.ReplaceLineEndings("\r\n"),
            "Server 1");

        var entry = file.Entry!;
        Assert.Equal(("Server 1", "srv01.corp", 3390), (entry.Name, entry.Host, entry.Port));
        Assert.Equal(("anna", "CORP"), (entry.UserName, entry.Domain));
        Assert.Equal(CredentialSource.Prompt, entry.Credential.Source);
        Assert.Equal(
            new ConnectionSettings
            {
                RedirectClipboard = false,
                RedirectAudioPlayback = false,
                ConnectToConsole = true,
                UseAllMonitors = true,
                ServerAuthentication = ServerAuthenticationMode.Require,
                GatewayHost = "gw.corp",
                GatewayPort = 8443,
            },
            entry.Overrides);
        Assert.Empty(file.NotShared);
    }

    [Fact]
    public void FileThatWantsToShareMore_IsNotObeyed_ButReported()
    {
        var file = RdpFile.Parse(
            "full address:s:evil.example\ndrivestoredirect:s:*\nredirectprinters:i:1\nredirectsmartcards:i:1\naudiocapturemode:i:1\nredirectclipboard:i:1\nauthentication level:i:0", "x");

        Assert.Equal(["drives", "printers", "smart cards", "microphone"], file.NotShared);
        Assert.Equal(ConnectionSettings.Empty, file.Entry!.Overrides);
    }

    [Theory]
    [InlineData("gatewayusagemethod:i:0")]
    [InlineData("gatewayusagemethod:i:4")]
    [InlineData("")]
    public void GatewayThatIsSwitchedOff_IsNotUsed(string usage) =>
        Assert.Null(RdpFile.Parse($"full address:s:a\ngatewayhostname:s:gw\n{usage}", "x").Entry!.Overrides.GatewayHost);

    [Theory]
    [InlineData("username:s:anna", "anna", null)]
    [InlineData("username:s:anna\ndomain:s:CORP", "anna", "CORP")]
    [InlineData("username:s:anna@corp.example", "anna@corp.example", null)]
    [InlineData("username:s:", null, null)]
    public void UserNames_AreRead(string lines, string? user, string? domain)
    {
        var entry = RdpFile.Parse($"full address:s:a\n{lines}", "x").Entry!;
        Assert.Equal((user, domain), (entry.UserName, entry.Domain));
    }

    [Fact]
    public void SeparatePort_IsUsed() =>
        Assert.Equal(3391, RdpFile.Parse("full address:s:a\nserver port:i:3391", "x").Entry!.Port);

    [Theory]
    [InlineData("")]
    [InlineData("just text")]
    [InlineData("full address:s:")]
    [InlineData("full address:s:two words")]
    [InlineData("full address:s:a\nremoteapplicationmode:i:1")]
    [InlineData("full address:s:a\nalternate shell:s:calc.exe")]
    [InlineData("full address:s:a\nloadbalanceinfo:s:tsv://farm")]
    public void FilesTheAppCantUse_SayWhy(string content)
    {
        var file = RdpFile.Parse(content, "x");
        Assert.Null(file.Entry);
        Assert.False(string.IsNullOrWhiteSpace(file.Problem));
    }
}
