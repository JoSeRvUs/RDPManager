using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.Services;
using RDPManager.Desktop.Views;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>What opens under the title bar is one kind of panel: same distance, width, space inside and first line.</summary>
public sealed class PanelTests
{
    private const double Bar = 36, Gap = 4, Inside = 13, Width = 296, Frame = 6; // Inside: 12 and the hairline

    private Window? _window;

    [AvaloniaFact]
    public void AllPanels_AreAlike_AndFlushWithWhatOpensThem()
    {
        var simulation = new Simulation();
        using var context = new TestContext(TestContext.SampleLibrary(), simulation.Services);
        context.Settings.Update(s => s with { CyberArk = s.CyberArk with { Enabled = true, Tenant = "contoso" } });
        context.Dialogs.OnPromptCredentials = p => { p.UserName = "admin"; p.Password = "secret"; return true; };
        var window = new MainWindow { DataContext = context.ViewModel, Width = 1280, Height = 800 };
        _window = window;
        window.Show();
        context.ViewModel.ConnectCommand.Execute(context.ViewModel.FindConnectionNode("DC01"));
        context.ViewModel.AvailableUpdate = new UpdateInfo("99.0.0", new Uri("https://github.com/"), null);
        Settle(window);

        var container = window.FindControl<ListBox>("SessionTabs")!.ContainerFromIndex(0)!;
        var tab = container.GetVisualDescendants().OfType<Grid>().First(g => g.ContextMenu is not null);
        ToolTip.SetIsOpen(tab, true);
        Settle(window);
        var card = Check<ToolTip>((Control)ToolTip.GetTip(tab)!);
        Assert.Equal(Place(container).X, card.X);
        ToolTip.SetIsOpen(tab, false);

        foreach (var (button, name) in new[] { (window.CyberArkButton, "CyberArkPanel"), (window.UpdateButton, "UpdatePanel") })
        {
            button.Flyout!.ShowAt(button);
            Settle(window);
            var panel = Check<FlyoutPresenter>(window.FindControl<Control>(name)!);
            Assert.Equal(Place(button).Right, panel.Right);
            Assert.Equal(card.Width, panel.Width);
            button.Flyout.Hide();
        }

        // In the session's own window the card hangs from its name, flush with the session.
        context.ViewModel.DetachSessionCommand.Execute(context.ViewModel.SelectedSession);
        Settle(window);
        _window = window.SessionWindows.Single();
        var info = _window.GetVisualDescendants().OfType<SessionHeader>().Single().FindControl<Grid>("Info")!;
        ToolTip.SetIsOpen(info, true);
        Settle(_window);
        Assert.Equal(Frame, Check<ToolTip>((Control)ToolTip.GetTip(info)!).X);
        ToolTip.SetIsOpen(info, false);

        window.SessionWindows.Single().Close();
        context.ViewModel.CloseAllSessions();
        window.Close();
    }

    private Rect Check<TSurface>(Control content)
        where TSurface : Control
    {
        var surface = Place(content.FindAncestorOfType<TSurface>()!);
        var header = Place(content.GetVisualDescendants().OfType<PanelHeader>().Single());
        Assert.Equal(Bar + Gap, surface.Y);
        Assert.Equal(new Point(surface.X + Inside, surface.Y + Inside), header.TopLeft);
        Assert.Equal(Width, header.Width);
        return surface;
    }

    /// <summary>In the window; a panel can be a window of its own.</summary>
    private Rect Place(Visual visual)
    {
        var corner = visual.PointToScreen(default) - _window!.PointToScreen(default);
        return new Rect(new Point(corner.X, corner.Y), visual.Bounds.Size);
    }

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
