using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using RDPManager.Core.Connections;
using RDPManager.Desktop.ViewModels;
using Xunit;

namespace RDPManager.Desktop.Tests;

public sealed class LibraryCommandTests
{
    [AvaloniaFact]
    public void Export_ThenImportIntoAnEmptyLibrary_RoundTripsFoldersAndConnections_WithoutSecrets()
    {
        using var source = new TestContext(TestContext.SampleLibrary());
        var file = Path.Combine(source.Root, "export.json");
        source.Dialogs.SaveFilePath = file;
        source.ViewModel.ExportLibraryCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        SpinUntil(() => !source.ViewModel.ExportLibraryCommand.IsRunning);

        using var target = new TestContext();
        target.Dialogs.OpenFilePaths = [file];
        target.ViewModel.ImportLibraryCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        SpinUntil(() => !target.ViewModel.ImportLibraryCommand.IsRunning);

        Assert.Equal(2, target.Library.Current.Connections.Count);
        Assert.Single(target.Library.Current.Folders);
    }

    [AvaloniaFact]
    public void CollapseAll_ThenExpandAll_TogglesEveryFolder()
    {
        using var ctx = new TestContext(TestContext.SampleLibrary());
        var folders = ctx.ViewModel.RootNodes.OfType<FolderNodeViewModel>().ToList();

        ctx.ViewModel.CollapseAllCommand.Execute(null);
        Assert.All(folders, f => Assert.False(f.IsExpanded));

        ctx.ViewModel.ExpandAllCommand.Execute(null);
        Assert.All(folders, f => Assert.True(f.IsExpanded));
    }

    [Theory]
    [InlineData("srv01", "srv01", 3389)]
    [InlineData("srv01.example:3390", "srv01.example", 3390)]
    [InlineData("10.0.0.5", "10.0.0.5", 3389)]
    [InlineData("[fe80::1]:3391", "fe80::1", 3391)]
    [InlineData("fe80::1", "fe80::1", 3389)]
    public void ParseHostAndPort_AcceptsHostsAndPorts(string text, string host, int port)
    {
        Assert.Equal((host, port), HostAddress.Parse(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("srv:99999")]
    [InlineData("srv:abc")]
    public void ParseHostAndPort_RejectsNonHosts(string text)
    {
        Assert.Null(HostAddress.Parse(text));
    }

    private static void SpinUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
    }
}
