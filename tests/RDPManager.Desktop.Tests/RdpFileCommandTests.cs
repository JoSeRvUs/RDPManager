using System.Text;
using Avalonia.Headless.XUnit;
using RDPManager.Core.Sessions;
using Xunit;

namespace RDPManager.Desktop.Tests;

public sealed class RdpFileCommandTests
{
    private static string WriteFile(TestContext context, string name, string content)
    {
        Directory.CreateDirectory(context.Root);
        var path = Path.Combine(context.Root, name);
        File.WriteAllText(path, content, Encoding.Unicode); // as Windows saves them
        return path;
    }

    [AvaloniaFact]
    public async Task Import_AddsNewConnections_OnlyOnce_AndNamesTheBadOnes()
    {
        using var context = new TestContext();
        context.Dialogs.OpenFilePaths =
        [
            WriteFile(context, "Alpha.rdp", "full address:s:alpha\r\ndrivestoredirect:s:*\r\n"),
            WriteFile(context, "Beta.RDP", "full address:s:beta:3390\r\ngatewayhostname:s:gw\r\ngatewayusagemethod:i:1"),
            WriteFile(context, "App.rdp", "full address:s:farm\r\nremoteapplicationmode:i:1"),
        ];
        await context.ViewModel.ImportLibraryCommand.ExecuteAsync(null);

        Assert.Equal(["Alpha", "Beta"], context.Library.Current.Connections.Select(c => c.Name));
        var question = Assert.Single(context.Dialogs.Questions);
        Assert.Contains("App.rdp", question, StringComparison.Ordinal);
        Assert.Contains("drives", question, StringComparison.Ordinal);
        Assert.Contains("(gateway: gw", question, StringComparison.Ordinal);

        await context.ViewModel.ImportLibraryCommand.ExecuteAsync(null);
        Assert.Equal(2, context.Library.Current.Connections.Count);
        Assert.Equal("Nothing to import", context.Dialogs.Messages[^1]);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpeningAFile_AsksFirst_AndConnectsWithoutSaving(bool agree)
    {
        var simulation = new Simulation();
        using var context = new TestContext(services: simulation.Services);
        context.Dialogs.ConfirmResult = agree;
        context.Dialogs.OnPromptCredentials = p =>
        {
            p.Password = "secret";
            return true;
        };
        await context.ViewModel.OpenRdpFileAsync(WriteFile(context, "Server.rdp", "full address:s:srv\r\nusername:s:CORP\\anna\r\nredirectprinters:i:1"));

        Assert.Contains("srv", context.Dialogs.Questions.Single(), StringComparison.Ordinal);
        Assert.Empty(context.Library.Current.Connections);
        Assert.Equal(agree ? 1 : 0, simulation.Hosts.Count);
        if (agree)
        {
            Assert.Equal(SessionState.Connecting, Assert.Single(context.ViewModel.Sessions).State);
            Assert.Equal("anna", simulation.Engine.Connection!.UserName);
            Assert.False(simulation.Engine.Connection.Settings.RedirectPrinters);
        }
    }

    [AvaloniaFact]
    public async Task MissingFile_IsReported()
    {
        using var context = new TestContext();
        await context.ViewModel.OpenRdpFileAsync(Path.Combine(context.Root, "gone.rdp"));
        Assert.Equal("File not opened", Assert.Single(context.Dialogs.Messages));
    }
}
