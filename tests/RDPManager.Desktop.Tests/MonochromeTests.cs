using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDPManager.Core.Connections;
using RDPManager.Desktop.Services;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>The app is black, white and grey; colour only shows a state (or is one the user gave an icon).</summary>
public sealed class MonochromeTests
{
    [AvaloniaFact]
    public void OnlyStatusTokens_HaveAColour()
    {
        foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
        {
            var tokens = (ResourceDictionary)Application.Current!.Resources.ThemeDictionaries[theme];
            var coloured = tokens
                .Select(t => (Key: (string)t.Key, Color: t.Value switch { ISolidColorBrush b => b.Color, Color c => c, _ => default }))
                .Where(t => !DesignTokens.IsStatus(t.Key) && Math.Max(t.Color.R, Math.Max(t.Color.G, t.Color.B)) - Math.Min(t.Color.R, Math.Min(t.Color.G, t.Color.B)) > 9)
                .Select(t => $"{theme}: {t.Key} {t.Color}");
            Assert.Empty(coloured);
        }
    }

    [AvaloniaFact]
    public void Text_IsReadableOnEverySurface()
    {
        foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
        {
            var tokens = (ResourceDictionary)Application.Current!.Resources.ThemeDictionaries[theme];
            Color Get(string key) => ((ISolidColorBrush)tokens[key]!).Color;
            var selected = Over(Get("SelectedBrush"), Get("CardBrush"));
            foreach (var (text, surface, name) in new[]
            {
                ("TextBrush", selected, "selected row"), ("Text2Brush", Get("CardBrush"), "card"), ("Text3Brush", Get("CardBrush"), "card"),
                ("Text3Brush", Get("FrameBrush"), "frame"), ("Text3Brush", Get("FieldBrush"), "field"), ("Text2Brush", Get("TabBrush"), "tab"),
                ("TextBrush", Get("TabHoverBrush"), "tab"), ("TextBrush", Get("TabSelectedBrush"), "selected tab"),
                ("TextBrush", Get("ButtonBrush"), "button"), ("OnAccentBrush", Get("AccentBrush"), "primary button"),
                ("OnDangerBrush", Get("DangerBrush"), "delete button"), ("TextBrush", Get("ErrorSurfaceBrush"), "error"),
                ("ErrorTextBrush", Get("CardBrush"), "card"), ("BannerTextBrush", Get("BannerBrush"), "banner"),
            })
            {
                Assert.True(Contrast(Get(text), surface) >= 4.5, $"{theme}: {text} on {name} {Contrast(Get(text), surface):0.0}:1");
            }

            Assert.True(Contrast(Get("ActiveSessionBrush"), Get("FrameBrush")) is >= 2.5 and <= 6, "the active session is marked, but softly");
        }
    }

    private static Color Over(Color top, Color below)
    {
        byte Mix(byte a, byte b) => (byte)((a * top.A / 255.0) + (b * (255 - top.A) / 255.0));
        return Color.FromRgb(Mix(top.R, below.R), Mix(top.G, below.G), Mix(top.B, below.B));
    }

    private static double Contrast(Color a, Color b)
    {
        static double Luminance(Color c)
        {
            static double Channel(byte v) => v / 255.0 is var s && s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            return (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
        }

        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    [Fact]
    public void EveryIcon_HasAFilledVariant() =>
        Assert.All(Enum.GetValues<ConnectionIcon>(), icon => Assert.NotEmpty(Icons.Filled(Icons.For(icon))));

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheSwitchedOnButton_ShowsItsIcon(bool alreadyOn)
    {
        using var context = new TestContext(TestContext.SampleLibrary());
        context.ViewModel.IsSideBySide = alreadyOn;
        var window = new MainWindow { DataContext = context.ViewModel };
        window.Show();
        var session = new SessionViewModel(context.ViewModel, new ConnectionEntry { Id = Guid.NewGuid(), Name = "S", Host = "s" });
        session.MarkReopened();
        context.ViewModel.Sessions.Add(session);
        context.ViewModel.SelectedSession = session;
        Dispatcher.UIThread.RunJobs();
        context.ViewModel.IsSideBySide = true;
        Dispatcher.UIThread.RunJobs();

        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("on"));
        Assert.Same(window.FindResource(window.ActualThemeVariant, "SelectedBrush"), button.Background);
        Assert.Same(window.FindResource(window.ActualThemeVariant, "TextBrush"), ((TextBlock)button.Content!).Foreground);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoWindow_ShowsBlue(bool dark)
    {
        using var context = new TestContext(TestContext.SampleLibrary());
        var library = context.Library.Current;
        var settings = new AppSettings();
        var app = Application.Current!;
        var before = app.RequestedThemeVariant;
        app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        try
        {
            context.ViewModel.SelectedNode = context.ViewModel.Rows[^1];
            Window[] windows =
            [
                new MainWindow { DataContext = context.ViewModel, Width = 1280, Height = 800 },
                new CredentialPromptWindow { DataContext = new CredentialPromptViewModel("DC01", "dc01.contoso.com", "admin", "CORP", null) },
                new MessageWindow("Import", "Import?", "Import", showCancel: true),
                .. Enumerable.Range(0, SettingsViewModel.AboutSection + 1).Select(section => new SettingsWindow
                {
                    DataContext = new SettingsViewModel(settings, context.Paths, context.ViewModel) { SelectedSection = section },
                }),

                // Section 0 offers the icon colours, blue among them.
                .. Enumerable.Range(1, 5).Select(section => new ConnectionEditorWindow
                {
                    DataContext = new ConnectionEditorViewModel(library, settings.Defaults, library.Connections[0], null) { SelectedSection = section },
                }),
            ];
            Assert.All(windows.Select(BluePixels), x => Assert.True(x.Count == 0, $"{x.Window}: {x.Count} blue pixels"));
        }
        finally
        {
            app.RequestedThemeVariant = before;
        }
    }

    private static (string Window, int Count) BluePixels(Window window)
    {
        TextOptions.SetTextRenderingMode(window, TextRenderingMode.Antialias); // ClearType edges are coloured
        window.Show();
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var stride = frame.PixelSize.Width * 4;
        var pixels = new byte[stride * frame.PixelSize.Height];
        using (var buffer = frame.Lock())
        {
            Assert.Equal(PixelFormat.Rgba8888, buffer.Format);
            Assert.Equal(stride, buffer.RowBytes);
            System.Runtime.InteropServices.Marshal.Copy(buffer.Address, pixels, 0, pixels.Length);
        }

        window.Close();
        var count = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 2] - Math.Max(pixels[i], pixels[i + 1]) > 24)
            {
                count++;
            }
        }

        return ($"{window.GetType().Name} '{window.Title}'", count);
    }
}
