using System.Diagnostics;
using Avalonia.Headless.XUnit;
using RDPManager.Core.Connections;
using RDPManager.Desktop.ViewModels;
using RDPManager.Storage;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>Regression tests for lag in large libraries: small edits must not rebuild the whole tree.</summary>
public sealed class PerformanceTests
{
    private static LibraryData LargeLibrary()
    {
        var folders = Enumerable.Range(0, 30).Select(i => new Folder { Id = Guid.NewGuid(), Name = "Folder " + i }).ToList();
        var connections = Enumerable.Range(0, 600)
            .Select(i => new ConnectionEntry { Id = Guid.NewGuid(), Name = "srv-" + i, Host = $"srv-{i}.example", FolderId = folders[i % folders.Count].Id })
            .ToList();
        return new LibraryData { Folders = folders, Connections = connections };
    }

    [AvaloniaFact]
    public void ToggleFavorite_UpdatesTheRowInPlace_WithoutRebuildingTheTree()
    {
        using var ctx = new TestContext(LargeLibrary());
        var firstFolder = ctx.ViewModel.RootNodes.OfType<FolderNodeViewModel>().First();
        var row = firstFolder.Children.OfType<ConnectionNodeViewModel>().First();

        var watch = Stopwatch.StartNew();
        ctx.ViewModel.ToggleFavoriteCommand.Execute(row);
        watch.Stop();

        Assert.Same(firstFolder, ctx.ViewModel.RootNodes.OfType<FolderNodeViewModel>().First()); // no rebuild
        Assert.True(row.IsFavorite);
        Assert.True(ctx.Library.Current.FindConnection(row.Entry.Id)!.IsFavorite);
        Assert.True(watch.ElapsedMilliseconds < 50, $"toggle took {watch.ElapsedMilliseconds} ms");
    }

    [AvaloniaFact]
    public void ToggleFavorite_IsPersisted_AfterFlush()
    {
        using var ctx = new TestContext(LargeLibrary());
        var row = ctx.ViewModel.RootNodes.OfType<FolderNodeViewModel>().First().Children.OfType<ConnectionNodeViewModel>().First();

        ctx.ViewModel.ToggleFavoriteCommand.Execute(row);
        ctx.ViewModel.FlushStorage();

        var reloaded = AtomicJsonFile.Load<LibraryData>(ctx.Paths.LibraryFile, StorageJson.Options).Value!;
        Assert.True(reloaded.FindConnection(row.Entry.Id)!.IsFavorite);
    }

    [AvaloniaFact]
    public void ToggleFavorite_AddsTheFavouritesGroup_WithoutRebuildingTheTree()
    {
        using var ctx = new TestContext(LargeLibrary());
        var firstFolder = ctx.ViewModel.RootNodes.OfType<FolderNodeViewModel>().First();
        var row = firstFolder.Children.OfType<ConnectionNodeViewModel>().First();

        ctx.ViewModel.ToggleFavoriteCommand.Execute(row);

        Assert.IsType<FavoritesNodeViewModel>(ctx.ViewModel.Rows[0]);
        Assert.Equal(row.Name, ctx.ViewModel.Rows[1].Name);
        Assert.Same(firstFolder, ctx.ViewModel.RootNodes.OfType<FolderNodeViewModel>().First());
    }

    [AvaloniaFact]
    public void CollapseAll_ThenExpandAll_On600Connections_IsFast()
    {
        using var ctx = new TestContext(LargeLibrary());
        var watch = Stopwatch.StartNew();
        ctx.ViewModel.CollapseAllCommand.Execute(null);
        Assert.Equal(30, ctx.ViewModel.Rows.Count);
        ctx.ViewModel.ExpandAllCommand.Execute(null);
        watch.Stop();

        Assert.Equal(630, ctx.ViewModel.Rows.Count);
        Assert.True(watch.ElapsedMilliseconds < 200, $"collapse + expand took {watch.ElapsedMilliseconds} ms");
    }
}
