using RDPManager.Core.Connections;
using RDPManager.Desktop.ViewModels;
using Xunit;

namespace RDPManager.Desktop.Tests;

public sealed class EditorViewModelTests
{
    [Fact]
    public void ConnectionEditor_RequiresAValidHostAndPort()
    {
        var vm = new ConnectionEditorViewModel(LibraryData.Empty, ConnectionSettings.SecureDefaults, null, null);

        Assert.False(vm.TryComplete());
        vm.Host = "server 01";
        Assert.False(vm.TryComplete());
        vm.Host = "server01";
        vm.Port = "70000";
        Assert.False(vm.TryComplete());
        vm.Port = "3389";
        Assert.True(vm.TryComplete());
        Assert.Equal("server01", vm.Result!.Name);
    }

    [Fact]
    public void ConnectionEditor_ShowsInheritedValueFromTheSelectedFolder()
    {
        var folder = new Folder { Id = Guid.NewGuid(), Name = "Servers", Overrides = new ConnectionSettings { RedirectPrinters = true } };
        var library = new LibraryData { Folders = [folder] };
        var vm = new ConnectionEditorViewModel(library, ConnectionSettings.SecureDefaults, null, null);
        var printers = vm.Overrides.Toggles.Single(t => t.Label == "Printers");

        Assert.Equal("Inherit (off)", printers.Options[0]);
        vm.SelectedFolder = vm.Folders.Single(f => f.Id == folder.Id);
        Assert.Equal("Inherit (on)", printers.Options[0]);
    }

    [Fact]
    public void SettingsOverrides_RoundTripsEveryValue()
    {
        var original = new ConnectionSettings
        {
            RedirectClipboard = false,
            RedirectPrinters = true,
            UseAllMonitors = true,
            WindowsKeysInSession = false,
            ServerAuthentication = ServerAuthenticationMode.Require,
            GatewayHost = "gw.corp",
            GatewayPort = 8443,
        };

        var vm = new SettingsOverridesViewModel(original, ConnectionSettings.SecureDefaults);

        Assert.Equal(original, vm.ToSettings());
    }

    [Fact]
    public void SettingsOverrides_RejectsInvalidGatewayPort()
    {
        var vm = new SettingsOverridesViewModel(ConnectionSettings.Empty, ConnectionSettings.SecureDefaults) { GatewayPort = "abc" };

        Assert.NotNull(vm.Validate());
    }

    [Fact]
    public void FolderEditor_CannotMoveAFolderIntoItsOwnSubfolder()
    {
        var parent = new Folder { Id = Guid.NewGuid(), Name = "Parent" };
        var child = new Folder { Id = Guid.NewGuid(), Name = "Child", ParentId = parent.Id };
        var library = new LibraryData { Folders = [parent, child] };

        var vm = new FolderEditorViewModel(library, ConnectionSettings.SecureDefaults, parent, null);

        Assert.DoesNotContain(vm.Parents, p => p.Id == child.Id || p.Id == parent.Id);
    }
}
