using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using RDPManager.Core.Connections;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>The interface speaks in labels, never in sentences (UI-UX.md, "Wording"), also in what is added later.</summary>
public sealed class WordingTests
{
    private const int LongestText = 72;

    [AvaloniaFact]
    public void NoWindow_HasASentence()
    {
        using var context = new TestContext(TestContext.SampleLibrary());
        var library = context.Library.Current;
        var settings = new AppSettings();
        Window[] windows =
        [
            new MainWindow { DataContext = context.ViewModel, Width = 1280, Height = 800 },
            new SettingsWindow { DataContext = new SettingsViewModel(settings, context.Paths, context.ViewModel) },
            new FolderEditorWindow { DataContext = new FolderEditorViewModel(library, settings.Defaults, library.Folders[0], null) },
            new ConnectionEditorWindow { DataContext = new ConnectionEditorViewModel(library, settings.Defaults, library.Connections[0], null) },
            new CredentialPromptWindow { DataContext = new CredentialPromptViewModel("DC01", "dc01.contoso.com", "admin", "CORP", null) },
            new CyberArkAccountWindow { DataContext = new CyberArkAccountPromptViewModel([CyberArkChoice.TemporaryAccount], null) },
            new CyberArkSignInWindow { DataContext = new CyberArkSignInViewModel("contoso", "anna.berg@company.example", false, null, _ => throw new NotSupportedException(), _ => { }, null) },
        ];
        Assert.Empty(windows.SelectMany(Sentences));
    }

    private static List<string> Sentences(Window window)
    {
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var texts = window.GetLogicalDescendants().OfType<Control>()
            .SelectMany(c => new[]
            {
                (c as TextBlock)?.Text, (c as TextBox)?.PlaceholderText, (c as ContentControl)?.Content as string, (c as MenuItem)?.Header as string,
                ToolTip.GetTip(c) as string,
            })
            .OfType<string>()
            .Where(t => !t.Contains('\\', StringComparison.Ordinal)) // paths
            .ToList();
        window.Close();
        Assert.NotEmpty(texts);
        return texts.Where(IsSentence).Select(t => $"{window.GetType().Name}: {t}").Distinct().ToList();
    }

    private static bool IsSentence(string text) =>
        text.Length > LongestText || text.EndsWith('?') || (text.EndsWith('.') && !text.EndsWith("...", StringComparison.Ordinal))
        || text.Contains(". ", StringComparison.Ordinal) || text.Contains("? ", StringComparison.Ordinal);
}
