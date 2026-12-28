using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDPManager.Core.Connections;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>Everything that can be used has a name a screen reader can say, also what is added later.</summary>
public sealed class AccessibilityTests
{
    [AvaloniaFact]
    public void EverythingUsable_HasAReadableName()
    {
        using var context = new TestContext(TestContext.SampleLibrary());
        var library = context.Library.Current;
        var settings = new AppSettings();
        var entry = library.Connections[0];
        context.ViewModel.SearchText = "corp";

        Window[] windows =
        [
            new MainWindow { DataContext = context.ViewModel, Width = 1280, Height = 800 },
            new SettingsWindow { DataContext = new SettingsViewModel(settings, context.Paths, context.ViewModel) },
            new FolderEditorWindow { DataContext = new FolderEditorViewModel(library, settings.Defaults, library.Folders[0], null) },
            new CredentialPromptWindow { DataContext = new CredentialPromptViewModel("DC01", "dc01.contoso.com", "admin", "CORP", null) },
            .. Enumerable.Range(0, 6).Select(section => new ConnectionEditorWindow
            {
                DataContext = new ConnectionEditorViewModel(library, settings.Defaults, entry, null) { SelectedSection = section },
            }),
        ];
        Assert.Empty(windows.SelectMany(UnnamedControls));
    }

    private static List<string> UnnamedControls(Window window)
    {
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var usable = window.GetVisualDescendants().OfType<Control>()
            .Where(c => c is Button or TextBox or ComboBox or ListBoxItem && c.IsEffectivelyVisible && c.TemplatedParent is null or Controls.DialogLayout)
            .ToList();
        Assert.NotEmpty(usable);
        var unnamed = usable
            .Select(c => (Control: c, Name: ControlAutomationPeer.CreatePeerForElement(c).GetName()))
            .Where(x => !x.Name.Any(char.IsLetter) || x.Name.Contains("Avalonia.", StringComparison.Ordinal) || x.Name.Contains("RDPManager.Desktop", StringComparison.Ordinal))
            .Select(x => $"{window.GetType().Name}: {x.Control.GetType().Name} {x.Control.Name} '{x.Name}' ({AutomationProperties.GetName(x.Control)})")
            .ToList();
        window.Close();
        return unnamed;
    }
}
