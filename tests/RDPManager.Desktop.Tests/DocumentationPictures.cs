using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using RDPManager.Core.Connections;
using RDPManager.Desktop.Services;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using RDPManager.Integrations.CyberArk;
using RDPManager.Storage;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>
/// The pictures of the README and the guide: the real windows with the sample library, simulated sessions and made-up
/// desktops. They are drawn in every test run, so they can't stop working; <c>tools/New-Pictures.ps1</c> writes them to docs/images.
/// </summary>
public sealed class DocumentationPictures : IDisposable
{
    private static readonly string Folder = Environment.GetEnvironmentVariable("RDPMANAGER_PICTURES") is { Length: > 0 } folder
        ? folder
        : Path.Combine(AppContext.BaseDirectory, "snapshots", "docs");

    private readonly Simulation _simulation = new();
    private readonly TestContext _context;
    private readonly MainViewModel _app;

    public DocumentationPictures()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var samples = Path.Combine(AppContext.BaseDirectory, "SampleLibrary");
        _context = new TestContext(AtomicJsonFile.Load<LibraryData>(Path.Combine(samples, "library.json"), StorageJson.Options).Value, _simulation.Services);
        var settings = AtomicJsonFile.Load<AppSettings>(Path.Combine(samples, "settings.json"), StorageJson.Options).Value!;
        _context.Settings.Update(_ => settings with { CyberArk = settings.CyberArk with { Enabled = false } });
        _context.Dialogs.OnPromptCredentials = p =>
        {
            p.Password = "x";
            return true;
        };
        _app = new MainViewModel(_context.Library, _context.Settings, _context.Dialogs, _context.Paths, _simulation.Services)
        {
            UpdateInstaller = new UpdateInstaller(_context.Paths.UpdateDirectory),
        };
    }

    public void Dispose()
    {
        ThemeManager.Apply(AppTheme.System);
        _context.Dispose();
    }

    private static void Settle() => Dispatcher.UIThread.RunJobs();

    private SessionViewModel Open(string name, DesktopContent content)
    {
        _app.ConnectCommand.Execute(_app.FindConnectionNode(name));
        Settle();
        var host = _simulation.Engine;
        ((Border)host.View).Child = new DrawnDesktop(name, content);
        host.SignIn(1920, 1080);
        host.Measure(12, 84_300);
        Settle();
        return _app.Sessions.Single(s => s.Title == name);
    }

    private MainWindow Window(double width = 1280, double height = 800)
    {
        var window = new MainWindow { DataContext = _app, Width = width, Height = height };
        window.Show();
        Settle();
        return window;
    }

    private static void Picture(Window window, string name, PixelRect? part = null)
    {
        const int scale = 2;
        if (!window.IsVisible)
        {
            window.Show();
        }

        TextOptions.SetTextRenderingMode(window, TextRenderingMode.Antialias); // no coloured edges in a scaled picture
        window.SetRenderScaling(scale);
        Settle();
        window.UpdateLayout();
        Settle();
        using var frame = window.CaptureRenderedFrame()!;
        Directory.CreateDirectory(Folder);
        var file = Path.Combine(Folder, name + ".png");
#pragma warning disable CS0618
        if (part is { } p)
        {
            using var cut = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(p.Width * scale, p.Height * scale));
            using (var context = cut.CreateDrawingContext())
            {
                context.DrawImage(frame, new Rect(p.X * scale, p.Y * scale, p.Width * scale, p.Height * scale), new Rect(0, 0, p.Width * scale, p.Height * scale));
            }

            cut.Save(file);
        }
        else
        {
            frame.Save(file);
        }
#pragma warning restore CS0618
        Assert.True(new FileInfo(file).Length > 5_000);
    }

    [AvaloniaTheory]
    [InlineData(AppTheme.Dark, "main-dark")]
    [InlineData(AppTheme.Light, "main-light")]
    public void MainWindow(AppTheme theme, string name)
    {
        ThemeManager.Apply(theme);
        var window = Window();
        Open("VIE-DC-01", DesktopContent.Terminal);
        Open("MUC-JUMP-01", DesktopContent.Events);
        Open("VIE-APP-01", DesktopContent.Performance);
        Picture(window, name);
        window.Close();
    }

    [AvaloniaFact]
    public void SideBySide_Search_AndTree()
    {
        ThemeManager.Apply(AppTheme.Dark);
        var window = Window();
        _app.IsSideBySide = true;
        Open("VIE-DC-01", DesktopContent.Terminal);
        Open("VIE-SQL-01", DesktopContent.Database);
        Open("MUC-JUMP-01", DesktopContent.Events);
        Open("VIE-APP-01", DesktopContent.Performance);
        Picture(window, "side-by-side");
        Picture(window, "tree", new PixelRect(0, 0, 292, 640));

        _app.SearchText = "sql";
        Settle();
        Picture(window, "search", new PixelRect(0, 0, 292, 400));
        window.Close();
    }

    [AvaloniaFact]
    public void OwnWindow_AndSessionCard()
    {
        ThemeManager.Apply(AppTheme.Dark);
        var session = Open("VIE-APP-01", DesktopContent.Performance);
        _app.DetachSessionCommand.Execute(session);
        Settle();
        var own = new SessionWindow(session) { Width = 960, Height = 600 };
        Picture(own, "own-window");

        var card = new Window
        {
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowDecorations = WindowDecorations.None,
            Content = new Border { Padding = new Thickness(14), Child = new SessionCard { DataContext = session } },
        };
        card[!Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty] = card.GetResourceObservable("CardBrush").ToBinding();
        Picture(card, "session-card");
        card.Close();
    }

    [AvaloniaFact]
    public void Dialogs()
    {
        ThemeManager.Apply(AppTheme.Dark);
        var library = _context.Library.Current;
        var defaults = _context.Settings.Current.EffectiveDefaults;
        var server = library.Connections.Single(c => c.Name == "VIE-SQL-01");
        Picture(new ConnectionEditorWindow { DataContext = new ConnectionEditorViewModel(library, defaults, server, null) }, "connection");
        Picture(new FolderEditorWindow { DataContext = new FolderEditorViewModel(library, defaults, library.Folders.Single(f => f.Id == server.FolderId), null) { SelectedSection = 2 } }, "folder");
        Picture(new SettingsWindow { DataContext = new SettingsViewModel(_context.Settings.Current, _context.Paths, _app) }, "settings");
        Picture(new CredentialPromptWindow { DataContext = new CredentialPromptViewModel("VIE-SQL-01", "vie-sql-prd-01.corp.example", "admin", "CORP", null) }, "sign-in");
    }

    [AvaloniaFact]
    public void CyberArk()
    {
        ThemeManager.Apply(AppTheme.Dark);
        _simulation.CyberArk.Accounts.Clear();
        _simulation.CyberArk.Accounts.Add(new CyberArkAccount("1", "adm-berg", "corp.example", "adm-berg", "Admins", "WinDomain"));
        _simulation.CyberArk.Accounts.Add(new CyberArkAccount("2", "svc-ops", "corp.example", "svc-ops", "Operations", "WinDomain"));
        var way = new CyberArkAccess { AccountId = "1", UserName = "adm-berg", Domain = "corp.example" };
        _context.Settings.Update(s => s with { CyberArk = s.CyberArk with { Enabled = true, Tenant = "contoso" }, Defaults = s.Defaults with { CyberArk = way } });
        var app = new MainViewModel(_context.Library, _context.Settings, _context.Dialogs, _context.Paths, _simulation.Services);
        var window = new MainWindow { DataContext = app, Width = 1100, Height = 640 };
        window.Show();
        app.SignInToCyberArkCommand.Execute(null);
        Settle();
        window.CyberArkButton.Flyout!.ShowAt(window.CyberArkButton);
        Settle();
        Picture(window, "cyberark", new PixelRect(560, 0, 540, 320));
        window.CyberArkButton.Flyout.Hide();
        app.SearchText = "new07.corp.example";
        Settle();
        Picture(window, "connect-to-host", new PixelRect(0, 0, 292, 150));
        window.Close();
    }

    [AvaloniaFact]
    public void Update()
    {
        ThemeManager.Apply(AppTheme.Dark);
        var window = Window();
        _app.AvailableUpdate = new UpdateInfo("1.1.0", new Uri("https://github.com/"), new UpdatePackage(new Uri("https://github.com/"), 1, string.Empty));
        Settle();
        window.UpdateButton.Flyout!.ShowAt(window.UpdateButton);
        Settle();
        Picture(window, "update", new PixelRect(740, 0, 540, 170));
        window.Close();
    }
}
