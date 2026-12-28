using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using Xunit;

namespace RDPManager.Desktop.Tests;

public sealed class MainWindowTests
{
    private static MainWindow Show(MainViewModel vm)
    {
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaFact]
    public void Library_ShowsFavouritesThenTheTree()
    {
        using var ctx = new TestContext(TestContext.SampleLibrary());
        var window = Show(ctx.ViewModel);

        Assert.Equal(2, ctx.ViewModel.RootNodes.Count);
        var folder = Assert.IsType<FolderNodeViewModel>(ctx.ViewModel.RootNodes[0]);
        Assert.Equal(1, folder.ConnectionCount);

        // Favourites (DC01) first, then the library; folders start collapsed.
        var rows = ctx.ViewModel.Rows;
        Assert.IsType<FavoritesNodeViewModel>(rows[0]);
        Assert.Equal(["Favourites", "DC01", "Infrastructure", "Jump"], rows.Select(r => r.Name));
        Assert.Equal([0, 1, 0, 0], rows.Select(r => r.Level));

        folder.IsExpanded = true;
        Assert.Equal(["Favourites", "DC01", "Infrastructure", "DC01", "Jump"], rows.Select(r => r.Name));
        Assert.Equal([folder.Folder.Id], ctx.Settings.Current.ExpandedFolders);
        window.Close();
    }

    [AvaloniaFact]
    public void Search_FindsNameHostAndTags_AndOffersTheTypedHost()
    {
        using var ctx = new TestContext(TestContext.SampleLibrary());
        Assert.False(ctx.ViewModel.IsSearching); // nothing typed: the panel shows the tree
        Assert.Empty(ctx.ViewModel.SearchResults);

        ctx.ViewModel.SearchText = "jump";
        Assert.True(ctx.ViewModel.IsSearching);
        Assert.Equal("Jump", Assert.Single(ctx.ViewModel.SearchResults).Title);

        ctx.ViewModel.SearchText = "corp";
        Assert.Equal([true, true, false], ctx.ViewModel.SearchResults.Select(i => i.IsConnection)); // Enter opens a connection first
        Assert.True(ctx.ViewModel.SearchResults[^1].Host is not null);

        ctx.ViewModel.SearchText = "new-server.example:3390";
        Assert.Equal("new-server.example:3390", Assert.Single(ctx.ViewModel.SearchResults).Host);
    }

    [AvaloniaFact]
    public void CollapsingAFolder_RemovesOnlyItsRows()
    {
        using var ctx = new TestContext(TestContext.SampleLibrary());
        var folder = ctx.ViewModel.RootNodes.OfType<FolderNodeViewModel>().Single();
        folder.IsExpanded = true;
        var before = ctx.ViewModel.Rows.Count;

        folder.IsExpanded = false;
        Assert.Equal(before - 1, ctx.ViewModel.Rows.Count);
        Assert.Same(folder, ctx.ViewModel.RootNodes[0]);

        folder.IsExpanded = true;
        Assert.Equal(before, ctx.ViewModel.Rows.Count);
    }

    [AvaloniaFact]
    public void HidingThePanel_GivesTheSessionTheFullWidth()
    {
        using var ctx = new TestContext(TestContext.SampleLibrary());
        var window = Show(ctx.ViewModel);
        var session = window.FindControl<Panel>("SessionArea")!;
        var withPanel = session.Bounds.Width;

        ctx.ViewModel.ToggleLibraryCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        Assert.True(session.Bounds.Width > withPanel + 200, $"session {withPanel} -> {session.Bounds.Width}");
        window.Close();
    }

    [AvaloniaFact]
    public void SessionTab_AppearsInTheTabStrip()
    {
        using var ctx = new TestContext(TestContext.SampleLibrary());
        var window = Show(ctx.ViewModel);
        var entry = ctx.Library.Current.Connections[0];
        var session = new SessionViewModel(ctx.ViewModel, entry);
        session.MarkPreparing("Waiting for credentials...");
        ctx.ViewModel.Sessions.Add(session);
        ctx.ViewModel.SelectedSession = session;
        Dispatcher.UIThread.RunJobs();

        var tabs = window.FindControl<ListBox>("SessionTabs")!;
        Assert.Single(tabs.GetRealizedContainers());
        Assert.True(tabs.Bounds.Height > 20, $"Tab strip height was {tabs.Bounds.Height}");
        Assert.True(session.IsStatusPageVisible);

        session.MarkFailed("The computer name could not be found.");
        Dispatcher.UIThread.RunJobs();
        Assert.True(session.CanReconnect);
        window.Close();
    }

    [AvaloniaFact]
    public void NewConnection_IsSavedToTheLibrary()
    {
        using var ctx = new TestContext(TestContext.SampleLibrary());
        ctx.Dialogs.OnEditConnection = vm =>
        {
            vm.Host = "sql01.corp";
            vm.Port = "3390";
            return vm.TryComplete();
        };

        ctx.ViewModel.NewConnectionCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var saved = Assert.Single(ctx.Library.Current.Connections, c => c.Host == "sql01.corp");
        Assert.Equal("sql01.corp", saved.Name);
        Assert.Equal(3390, saved.Port);
    }

    [AvaloniaFact]
    public void TheLibraryFile_IsEncrypted_AndHoldsNoPassword()
    {
        using var ctx = new TestContext(TestContext.SampleLibrary());
        ctx.Dialogs.OnPromptCredentials = p =>
        {
            p.Password = "p@ss-never-saved";
            return true;
        };
        ctx.ViewModel.ConnectCommand.Execute(ctx.ViewModel.FindConnectionNode("Jump"));
        Dispatcher.UIThread.RunJobs();
        ctx.ViewModel.FlushStorage();

        var bytes = File.ReadAllBytes(ctx.Paths.LibraryFile);
        Assert.True(Storage.UserDataProtection.IsProtected(bytes));
        Assert.DoesNotContain("jump.corp", System.Text.Encoding.UTF8.GetString(bytes), StringComparison.OrdinalIgnoreCase);
        var plain = System.Text.Encoding.UTF8.GetString(Storage.UserDataProtection.Unprotect(bytes));
        Assert.Contains("jump.corp", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("p@ss-never-saved", plain, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void TheSignInPrompt_RemembersOnlyTheUserName()
    {
        using var ctx = new TestContext(TestContext.SampleLibrary());
        ctx.Dialogs.OnPromptCredentials = p =>
        {
            p.UserName = "svc";
            p.Domain = "CORP";
            p.Password = "p@ss";
            return true;
        };
        ctx.ViewModel.ConnectCommand.Execute(ctx.ViewModel.FindConnectionNode("Jump"));
        Dispatcher.UIThread.RunJobs();

        var saved = Assert.Single(ctx.Library.Current.Connections, c => c.Name == "Jump");
        Assert.Equal(("svc", "CORP"), (saved.UserName, saved.Domain));
        Assert.True(Assert.Single(ctx.Dialogs.CredentialPrompts).CanRemember);
    }

    [AvaloniaFact]
    public void SideBySide_MarksOnlyTheActiveSession_AndRepeatsNothing()
    {
        var simulation = new Simulation();
        using var ctx = new TestContext(TestContext.SampleLibrary(), simulation.Services);
        ctx.Dialogs.OnPromptCredentials = p =>
        {
            p.Password = "x";
            return true;
        };
        var window = Show(ctx.ViewModel);
        ctx.ViewModel.IsSideBySide = true;
        foreach (var name in new[] { "DC01", "Jump" })
        {
            ctx.ViewModel.ConnectCommand.Execute(ctx.ViewModel.FindConnectionNode(name));
            Dispatcher.UIThread.RunJobs();
            simulation.Engine.SignIn();
        }

        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var area = window.FindControl<Panel>("SessionArea")!;
        Assert.DoesNotContain(area.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible); // the tabs name them
        var cells = SessionLayoutPanel.Cells(2, area.Bounds.Size);
        Assert.Equal(cells.Select(c => c.Deflate(SessionLayoutPanel.Frame).Size), simulation.Hosts.Select(h => h.View.Bounds.Size)); // the edge is around the session, never over it
        var frames = area.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("session")).ToList();
        Assert.All(frames, f => Assert.Equal(new Avalonia.Thickness(2 * SessionLayoutPanel.Frame), f.BorderThickness));
        Assert.Equal([false, true], frames.Select(f => f.BorderBrush == window.FindResource(window.ActualThemeVariant, "ActiveSessionBrush")));
        Assert.Equal(Avalonia.Media.Colors.Transparent, ((Avalonia.Media.ISolidColorBrush)frames[0].BorderBrush!).Color); // no outline around the others
        Assert.False(frames[0].FindAncestorOfType<ItemsControl>()!.ClipToBounds); // the outer half of the edge shows at the window's sides, too
        Snapshots.Save(window, "side-by-side");

        ctx.ViewModel.IsSideBySide = false;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.All(frames, f => Assert.Equal(default, f.BorderThickness)); // one session as a tab needs no frame
        window.Close();
    }

    [AvaloniaFact]
    public void StatusPage_AlwaysShowsReconnect_AndTheRestWhenThereIsRoom()
    {
        using var ctx = new TestContext(TestContext.SampleLibrary());
        var session = new SessionViewModel(ctx.ViewModel, new Core.Connections.ConnectionEntry { Id = Guid.NewGuid(), Name = "Primary database server of the enterprise", Host = "sql" });
        session.MarkReopened();
        ctx.ViewModel.Sessions.Add(session);
        ctx.ViewModel.SelectedSession = session;
        var view = new SessionView { DataContext = session };
        var window = new Window { Content = view };
        window.Show();
        foreach (var (width, height, details) in new[] { (103, 126, false), (600, 400, true), (160, 140, false), (900, 700, true) })
        {
            (view.Width, view.Height) = (width, height); // a cell that shrinks and grows with the number of sessions
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            Button Find(string text) => view.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == text);
            var reconnect = Find(session.ReconnectText);
            var origin = Avalonia.VisualExtensions.TranslatePoint(reconnect, default, view)!.Value;
            Assert.True(new Avalonia.Rect(view.Bounds.Size).Contains(new Avalonia.Rect(origin, reconnect.Bounds.Size)), $"cut off at {origin} in {width}x{height}");
            Assert.True(reconnect.Bounds.Width > 0);
            var others = Find(session.CloseText).GetVisualAncestors().OfType<StackPanel>().First(p => p.Classes.Contains("detail"));
            Assert.True(details == others.Bounds.Width > 0, $"details in {width}x{height}");
        }

        window.Close();
    }

    [AvaloniaFact]
    public void ManyTabs_ScrollSideways_WithoutChangingTheSession()
    {
        using var ctx = new TestContext(TestContext.SampleLibrary());
        var window = Show(ctx.ViewModel);
        for (var i = 0; i < 20; i++)
        {
            var session = new SessionViewModel(ctx.ViewModel, new Core.Connections.ConnectionEntry { Id = Guid.NewGuid(), Name = $"S{i}", Host = "s" });
            session.MarkReopened();
            ctx.ViewModel.Sessions.Add(session);
        }

        var tabs = window.FindControl<ListBox>("SessionTabs")!;
        foreach (var index in new[] { 0, 19, 10, 0 })
        {
            ctx.ViewModel.SelectedSession = ctx.ViewModel.Tabs[index];
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var tab = tabs.ContainerFromIndex(index)!;
            Assert.InRange(tab.Bounds.X, 0, tabs.Bounds.Width - tab.Bounds.Width + 0.5);
        }

        var strip = window.TopRight.Children.OfType<Border>().First(b => b.Width == 48);
        Assert.Equal(48, strip.Bounds.Width); // room to drag the window by, however many tabs there are

        // The wheel scrolls, and the strip stays where the user put it: the selected tab may be out of sight.
        var panel = tabs.GetVisualDescendants().OfType<TabStripPanel>().Single();
        Assert.True(panel.IsOverflowing);
        Assert.Equal(0, panel.Offset);
        var over = tabs.TranslatePoint(new Point(200, 14), window)!.Value;
        window.MouseWheel(over, new Vector(0, -5));
        Settle();
        Assert.Equal(310, panel.Offset);
        Assert.Same(ctx.ViewModel.Tabs[0], ctx.ViewModel.SelectedSession);
        window.UpdateLayout();
        Assert.Equal(310, panel.Offset);

        // The line under the tabs: its handle goes from one end to the other.
        var line = window.TabScroll;
        var y = line.Bounds.Height / 2;
        window.MouseDown(line.TranslatePoint(new Point(line.Bounds.Width - 1, y), window)!.Value, MouseButton.Left);
        Settle();
        Assert.True(panel.Offset > 310);
        window.MouseMove(line.TranslatePoint(new Point(line.Bounds.Width + 300, y), window)!.Value, RawInputModifiers.LeftMouseButton);
        Settle();
        Assert.Equal(panel.Extent - panel.Viewport, panel.Offset, 1);
        window.MouseMove(line.TranslatePoint(new Point(-300, y), window)!.Value, RawInputModifiers.LeftMouseButton);
        Settle();
        Assert.Equal(0, panel.Offset);
        window.MouseUp(line.TranslatePoint(new Point(-300, y), window)!.Value, MouseButton.Left);
        Assert.Same(ctx.ViewModel.Tabs[0], ctx.ViewModel.SelectedSession);

        void Settle()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }

        window.Close();
    }

    [Fact]
    public void TheTestLibrary_IsCopiedOnce_AndAgainWhenTheSampleChanges()
    {
        var root = Directory.CreateTempSubdirectory("rdpm-testlib-").FullName;
        try
        {
            var (source, folder) = (Path.Combine(root, "source"), Path.Combine(root, "data"));
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "library.json"), "1");
            Services.TestLibrary.Prepare(source, folder);
            var copy = Path.Combine(folder, "library.json");
            File.WriteAllText(copy, "edited while testing");

            Services.TestLibrary.Prepare(source, folder);
            Assert.Equal("edited while testing", File.ReadAllText(copy));

            File.WriteAllText(Path.Combine(source, "library.json"), "2");
            Services.TestLibrary.Prepare(source, folder);
            Assert.Equal("2", File.ReadAllText(copy));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
