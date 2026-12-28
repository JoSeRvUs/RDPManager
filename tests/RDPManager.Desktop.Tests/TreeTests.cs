using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDPManager.Core.Connections;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.Views;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>The structure of the connection tree: places, connector lines and scrolling sideways.</summary>
public sealed class TreeTests
{
    private const int Depth = 16;

    /// <summary>16 folders inside each other with one connection each, and 60 connections at the top level.</summary>
    private static LibraryData DeepLibrary()
    {
        var folders = new List<Folder>();
        var connections = new List<ConnectionEntry>();
        for (var i = 1; i <= Depth; i++)
        {
            var folder = new Folder { Id = Guid.NewGuid(), Name = $"Level {i:00}", ParentId = folders.LastOrDefault()?.Id };
            folders.Add(folder);
            connections.Add(new ConnectionEntry { Id = Guid.NewGuid(), Name = $"DEEP-{i:00}", Host = "h", FolderId = folder.Id });
        }

        connections.AddRange(Enumerable.Range(0, 60).Select(i => new ConnectionEntry { Id = Guid.NewGuid(), Name = $"TOP-{i:00}", Host = "h" }));
        return LibraryData.Empty with { Folders = folders, Connections = connections };
    }

    private static (MainWindow Window, ListBox Tree, ScrollViewer Scroll) Show(TestContext context)
    {
        var window = new MainWindow { DataContext = context.ViewModel };
        window.Show();
        Settle(window);
        var tree = window.FindControl<ListBox>("Tree")!;
        return (window, tree, tree.GetVisualDescendants().OfType<ScrollViewer>().First());
    }

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void EveryRow_KnowsItsPlace_SoItsLinesEndWhereTheBranchEnds()
    {
        using var context = new TestContext(DeepLibrary());
        context.ViewModel.ExpandAllCommand.Execute(null);

        var rows = context.ViewModel.Rows;
        foreach (var row in rows)
        {
            Assert.Equal(row.Parent is { } parent ? parent.Level + 1 : 0, row.Level);
            if (row.Parent is { } owner)
            {
                Assert.Equal(ReferenceEquals(owner.ChildNodes[^1], row), row.IsLastChild);
            }
        }

        Assert.Equal(Depth, rows.Max(r => r.Level));
        Assert.False(rows.Single(r => r.Name == "Level 02").IsLastChild); // DEEP-01 follows below its subtree
        Assert.True(rows.Single(r => r.Name == "DEEP-01").IsLastChild);
    }

    [AvaloniaFact]
    public void DeepFolders_KeepTheirIndent_AndTheTreeScrollsSideways()
    {
        using var context = new TestContext(DeepLibrary());
        var (window, tree, scroll) = Show(context);
        Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 0.5, "closed folders fit, so there is nothing to scroll");

        context.ViewModel.ExpandAllCommand.Execute(null);
        Settle(window);
        Assert.True(scroll.Extent.Width > scroll.Viewport.Width, $"{scroll.Extent.Width} in {scroll.Viewport.Width}");
        foreach (var guides in tree.GetVisualDescendants().OfType<TreeGuides>().Where(g => g.IsEffectivelyVisible && g.Node is not null))
        {
            Assert.Equal(TreeGuides.RowPadding + (guides.Node!.Level * TreeGuides.Indent), guides.Bounds.Width);
        }

        var names = tree.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("name") && t.IsEffectivelyVisible).ToList();
        Assert.NotEmpty(names);
        Assert.All(names, n => Assert.True(n.TranslatePoint(new Point(n.Bounds.Width, 0), tree.ItemsPanelRoot!)!.Value.X <= scroll.Extent.Width, n.Text));

        var width = scroll.Extent.Width;
        scroll.Offset = new Vector(0, scroll.Extent.Height); // only top-level rows are in sight now
        Settle(window);
        Assert.Equal(width, scroll.Extent.Width);

        context.ViewModel.CollapseAllCommand.Execute(null);
        Settle(window);
        Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 0.5, "nothing to scroll any more");
        window.Close();
    }

    [AvaloniaFact]
    public void SelectingADeepRow_BringsItsNameIntoSight_AndAnUpperRowScrollsBack()
    {
        using var context = new TestContext(DeepLibrary());
        var (window, tree, scroll) = Show(context);
        context.ViewModel.ExpandAllCommand.Execute(null);
        Settle(window);

        foreach (var name in new[] { "DEEP-16", "Level 01", "Level 09" })
        {
            var row = context.ViewModel.Rows.Single(r => r.Name == name);
            context.ViewModel.SelectedNode = row;
            Settle(window);
            var text = tree.ContainerFromItem(row)!.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("name"));
            var left = text.TranslatePoint(default, tree)!.Value.X;
            Assert.InRange(left, 0, scroll.Viewport.Width - text.Bounds.Width);
        }

        // A row that can already be read stays where it is.
        var before = scroll.Offset.X;
        context.ViewModel.SelectedNode = context.ViewModel.Rows.Single(r => r.Name == "Level 08");
        Settle(window);
        Assert.Equal(before, scroll.Offset.X);
        window.Close();
    }

    [AvaloniaFact]
    public void OneVeryLongName_DoesNotMakeTheTreeEndless()
    {
        var library = LibraryData.Empty with { Connections = [new ConnectionEntry { Id = Guid.NewGuid(), Name = new string('W', 400), Host = "h" }] };
        using var context = new TestContext(library);
        var (window, _, scroll) = Show(context);
        Assert.InRange(scroll.Extent.Width, TreeRowsPanel.MaxNameWidth, TreeRowsPanel.MaxNameWidth + 100);
        window.Close();
    }
}
