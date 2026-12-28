using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDPManager.Core.Connections;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>From a search result to its place in the tree, in a library where it is far down in closed folders.</summary>
public sealed class SearchTests : IDisposable
{
    private readonly TestContext _context = new(LargeLibrary());
    private readonly MainWindow _window;

    public SearchTests()
    {
        _window = new MainWindow { DataContext = _context.ViewModel, Width = 1000, Height = 600 };
        _window.Show();
        Settle();
    }

    private MainViewModel App => _context.ViewModel;

    public void Dispose()
    {
        _window.Close();
        _context.Dispose();
    }

    /// <summary>40 sites with two folders inside each other and 20 servers in the inner one.</summary>
    private static LibraryData LargeLibrary()
    {
        var folders = new List<Folder>();
        var connections = new List<ConnectionEntry>();
        for (var site = 0; site < 40; site++)
        {
            var outer = new Folder { Id = Guid.NewGuid(), Name = $"Site {site:00}" };
            var inner = new Folder { Id = Guid.NewGuid(), Name = $"Servers {site:00}", ParentId = outer.Id };
            folders.AddRange([outer, inner]);
            connections.AddRange(Enumerable.Range(0, 20).Select(i => new ConnectionEntry
            {
                Id = Guid.NewGuid(), Name = $"SRV-{site:00}-{i:00}", Host = $"srv-{site:00}-{i:00}.corp.example", FolderId = inner.Id,
            }));
        }

        return LibraryData.Empty with { Folders = folders, Connections = connections };
    }

    private void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        _window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private void SearchFor(string text)
    {
        _window.SearchBox.Focus();
        App.SearchText = text;
        Settle();
    }

    private Grid ResultRow(int index = 0) =>
        _window.ResultList.ContainerFromIndex(index)!.GetVisualDescendants().OfType<Grid>().First();

    private List<MenuItem> OpenMenu(Grid row)
    {
        var point = row.TranslatePoint(new Point(80, row.Bounds.Height / 2), _window)!.Value;
        _window.MouseDown(point, MouseButton.Right);
        _window.MouseUp(point, MouseButton.Right);
        Settle();
        return [.. row.ContextMenu!.Items.OfType<MenuItem>().Where(m => m.IsVisible)];
    }

    private void AssertOpenInTheTree(string name)
    {
        Assert.False(App.IsSearching);
        var row = Assert.IsType<ConnectionNodeViewModel>(App.SelectedNode);
        Assert.Equal(name, row.Name);
        for (var folder = row.Parent; folder is not null; folder = folder.Parent)
        {
            Assert.True(folder.IsExpanded);
            Assert.Contains(folder.Id, _context.Settings.Current.ExpandedFolders);
        }

        Assert.Equal(2, App.RootNodes.Count(r => r.IsExpanded) + App.RootNodes.SelectMany(r => r.ChildNodes).Count(r => r.IsExpanded)); // only its own folders
        var shown = _window.Tree.ContainerFromItem(row);
        Assert.NotNull(shown);
        var top = shown.TranslatePoint(default, _window.Tree)!.Value.Y;
        Assert.InRange(top, 0, _window.Tree.Bounds.Height - shown.Bounds.Height);
    }

    [AvaloniaFact]
    public void OpeningAResult_OpensItsFoldersInTheTree_AndScrollsToIt()
    {
        SearchFor("srv-31-07");
        App.OpenSearchResultCommand.Execute(null);
        Settle();
        AssertOpenInTheTree("SRV-31-07");
    }

    [AvaloniaFact]
    public void ATypedHostThatIsInTheLibrary_IsShownInTheTreeToo()
    {
        _ = App.ConnectToHostAsync("srv-22-03.corp.example");
        Settle();
        AssertOpenInTheTree("SRV-22-03");
    }

    [AvaloniaFact]
    public void ATypedHost_HasNoMenu()
    {
        SearchFor("new.corp.example");
        var row = ResultRow();
        OpenMenu(row);
        Assert.False(row.ContextMenu!.IsOpen);
    }

    [AvaloniaFact]
    public void TheMenuOfAResult_IsTheMenuOfTheTree_WithoutWhatChangesTheTree()
    {
        SearchFor("srv-31-07");
        var menu = OpenMenu(ResultRow()).Select(m => $"{m.Header}").ToList();
        Assert.Equal(["Connect", "Show in tree", "Properties...", "Add to favourites"], menu);
        Assert.True(ResultRow().ContextMenu!.IsOpen);
        ResultRow().ContextMenu!.Close();
        App.ShowInTreeCommand.Execute(App.SearchResults[0].Node);
        Settle();
        AssertOpenInTheTree("SRV-31-07");

        var row = _window.Tree.ContainerFromItem(App.SelectedNode!)!.GetVisualDescendants().OfType<Grid>().First(g => g.ContextMenu is not null);
        var inTree = OpenMenu(row).Select(m => $"{m.Header}").ToList();
        Assert.Equal(["Connect", "Properties...", "Rename", "Duplicate", "Add to favourites", "New connection...", "Delete"], inTree);
    }

    [AvaloniaFact]
    public void ConnectInTheMenu_LeavesTheSearch_AtThatPlaceInTheTree()
    {
        SearchFor("srv-31-07");
        var connect = OpenMenu(ResultRow())[0];
        connect.Command!.Execute(connect.CommandParameter);
        Settle();
        Assert.Single(_context.Dialogs.CredentialPrompts);
        AssertOpenInTheTree("SRV-31-07");
    }

    [AvaloniaFact]
    public void ConnectingAFavourite_LeavesTheTreeAsItIs()
    {
        SearchFor("srv-31-07");
        var favourites = OpenMenu(ResultRow()).Single(m => m.Header is "Add to favourites");
        favourites.Command!.Execute(favourites.CommandParameter);
        Assert.True(App.IsSearching);
        App.ClearSearchCommand.Execute(null);
        var favourite = App.Favorites.Children[0];
        App.ConnectCommand.Execute(favourite);
        Settle();
        Assert.DoesNotContain(App.RootNodes, r => r.IsExpanded);
    }
}
