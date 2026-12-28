using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDPManager.Core.Connections;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>One corner size in the whole app (UI-UX.md, "Type and size"), and no label that is cut off.</summary>
public sealed class CornerTests
{
    private const double Radius = 6;

    [AvaloniaFact]
    public void EveryWindow_HasTheSameCorners_AndUncutLabels()
    {
        var simulation = new Simulation();
        using var context = new TestContext(TestContext.SampleLibrary(), simulation.Services);
        context.Dialogs.OnPromptCredentials = p => { p.UserName = "admin"; p.Password = "secret"; return true; };
        var library = context.Library.Current;
        var settings = new AppSettings();
        var main = new MainWindow { DataContext = context.ViewModel, Width = 1280, Height = 800 };
        main.Show();
        foreach (var name in new[] { "DC01", "Jump" })
        {
            context.ViewModel.ConnectCommand.Execute(context.ViewModel.FindConnectionNode(name));
            Dispatcher.UIThread.RunJobs();
        }

        context.ViewModel.ToggleSideBySideCommand.Execute(null);
        Window[] windows =
        [
            main,
            .. Enumerable.Range(0, 6).Select(section => new SettingsWindow { DataContext = new SettingsViewModel(settings, context.Paths, context.ViewModel) { SelectedSection = section } }),
            .. Enumerable.Range(0, 6).Select(section => new ConnectionEditorWindow { DataContext = new ConnectionEditorViewModel(library, settings.Defaults, library.Connections[0], null) { SelectedSection = section } }),
            new FolderEditorWindow { DataContext = new FolderEditorViewModel(library, settings.Defaults, library.Folders[0], null) },
            new CredentialPromptWindow { DataContext = new CredentialPromptViewModel("DC01", "dc01.contoso.com", "admin", "CORP", null) },
            new CyberArkAccountWindow { DataContext = new CyberArkAccountPromptViewModel([CyberArkChoice.TemporaryAccount], null) },
        ];
        Assert.Empty(windows.SelectMany(Problems).Distinct());
    }

    private static List<string> Problems(Window window)
    {
        if (!window.IsVisible)
        {
            window.Show();
        }

        Dispatcher.UIThread.RunJobs();
        var visible = window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds is { Width: > 0, Height: > 0 }).ToList();
        var name = window.GetType().Name;
        var corners = visible.OfType<Border>()
            .Where(b => b.CornerRadius.TopLeft > Radius && b.CornerRadius.TopLeft < Math.Min(b.Bounds.Width, b.Bounds.Height) / 2) // more is a circle or a pill
            .Select(b => $"{name}: corner {b.CornerRadius.TopLeft} on {b.Name} {string.Join('.', b.Classes)}");
        var cut = visible.OfType<TextBlock>()
            .Where(t => t.TextLayout.TextLines.Any(l => l.HasCollapsed) && t.Text?.Contains('\\', StringComparison.Ordinal) != true) // paths may be long
            .Select(t => $"{name}: cut off \"{t.Text}\"");
        var problems = corners.Concat(cut).ToList();
        window.Close();
        return problems;
    }
}
