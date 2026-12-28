using RDPManager.Core.Connections;
using Xunit;

namespace RDPManager.Core.Tests.Connections;

public sealed class ConnectionSettingsTests
{
    [Fact]
    public void InheritFrom_TakesParentValue_WhenChildValueIsUnset()
    {
        var parent = new ConnectionSettings { RedirectPrinters = false, GatewayPort = 443 };
        var child = new ConnectionSettings { RedirectPrinters = true };

        var effective = child.InheritFrom(parent);

        Assert.True(effective.RedirectPrinters);
        Assert.Equal(443, effective.GatewayPort);
    }

    [Fact]
    public void InheritFrom_LeavesValueUnset_WhenNeitherLevelSetsIt()
    {
        var effective = ConnectionSettings.Empty.InheritFrom(ConnectionSettings.Empty);

        Assert.Equal(ConnectionSettings.Empty, effective);
    }

    [Fact]
    public void InheritFrom_ChainsTopDown_AppDefaultsThenFolderThenConnection()
    {
        var appDefaults = new ConnectionSettings { RedirectClipboard = true, RedirectPrinters = false };
        var folder = new ConnectionSettings { RedirectClipboard = false };
        var connection = new ConnectionSettings { UseAllMonitors = true };

        var effective = connection.InheritFrom(folder.InheritFrom(appDefaults));

        Assert.False(effective.RedirectClipboard);
        Assert.False(effective.RedirectPrinters);
        Assert.True(effective.UseAllMonitors);
    }

    [Fact]
    public void InheritFrom_Throws_WhenParentIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => ConnectionSettings.Empty.InheritFrom(null!));
    }

    [Fact]
    public void SecureDefaults_DisableDeviceRedirection_AndRequireServerAuthenticationPrompt()
    {
        var d = ConnectionSettings.SecureDefaults;

        Assert.False(d.RedirectPrinters);
        Assert.False(d.RedirectSmartCards);
        Assert.False(d.RedirectMicrophone);
        Assert.Equal(ServerAuthenticationMode.Warn, d.ServerAuthentication);
    }

    [Fact]
    public void AppSettings_EffectiveDefaults_FillsGapsFromSecureDefaults()
    {
        var settings = new AppSettings { Defaults = new ConnectionSettings { RedirectSmartCards = true } };

        var effective = settings.EffectiveDefaults;

        Assert.True(effective.RedirectSmartCards);
        Assert.False(effective.RedirectPrinters);
        Assert.Equal(ServerAuthenticationMode.Warn, effective.ServerAuthentication);
    }
}
