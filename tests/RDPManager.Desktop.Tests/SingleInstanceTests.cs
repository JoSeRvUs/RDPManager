using System.Collections.Concurrent;
using RDPManager.Desktop.Services;
using Xunit;

namespace RDPManager.Desktop.Tests;

public sealed class SingleInstanceTests
{
    [Fact]
    public async Task ALaterStart_IsHandedToTheRunningOne_WithItsFile()
    {
        var dataRoot = Path.Combine(Path.GetTempPath(), "rdpm-single-" + Guid.NewGuid().ToString("N"));
        using var first = SingleInstance.TryAcquire(dataRoot);
        Assert.NotNull(first);
        Assert.Null(SingleInstance.TryAcquire(dataRoot)); // a second start is not the running one

        var received = new BlockingCollection<string?>();
        first.Listen(received.Add);
        var file = Path.Combine(dataRoot, "Server.rdp");

        Assert.True(await Task.Run(() => SingleInstance.HandOver(dataRoot, file)));
        Assert.True(received.TryTake(out var handed, TimeSpan.FromSeconds(5)));
        Assert.Equal(file, handed);

        Assert.True(await Task.Run(() => SingleInstance.HandOver(dataRoot, null)));
        Assert.True(received.TryTake(out var shown, TimeSpan.FromSeconds(5)));
        Assert.Null(shown); // just show the window
    }

    [Fact]
    public void NoRunningOne_MeansTheStartGoesOnByItself()
    {
        var dataRoot = Path.Combine(Path.GetTempPath(), "rdpm-single-" + Guid.NewGuid().ToString("N"));

        Assert.False(SingleInstance.HandOver(dataRoot, null));
    }

    [Fact]
    public void AnotherDataFolder_IsAnotherInstance()
    {
        var root = Path.GetTempPath();

        Assert.Equal(SingleInstance.NameFor(Path.Combine(root, "a")), SingleInstance.NameFor(Path.Combine(root, "A") + "\\"));
        Assert.NotEqual(SingleInstance.NameFor(Path.Combine(root, "a")), SingleInstance.NameFor(Path.Combine(root, "b")));
    }

    [Theory]
    [InlineData(@"C:\Files\Server.rdp", @"C:\Files\Server.rdp")]
    [InlineData(@"C:\Files\Server.RDP", @"C:\Files\Server.RDP")]
    [InlineData(@"Server.rdp", null)]           // not a full path
    [InlineData(@"C:\Files\tool.exe", null)]    // not a Remote Desktop file
    [InlineData("", null)]
    [InlineData(null, null)]
    public void OnlyAFullPathToARemoteDesktopFile_IsOpened(string? line, string? expected) =>
        Assert.Equal(expected, SingleInstance.Parse(line));
}
