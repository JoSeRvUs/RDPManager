using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using RDPManager.Desktop.Services;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using Xunit;

namespace RDPManager.Desktop.Tests;

public sealed class UpdateCheckTests
{
    private const string Releases = """
    [
      { "tag_name": "v99.0.0-preview", "html_url": "https://github.com/acme/rdpm/releases/tag/v99.0.0-preview", "draft": false, "prerelease": true },
      { "tag_name": "v0.4.1", "html_url": "https://github.com/acme/rdpm/releases/tag/v0.4.1", "draft": false, "prerelease": false },
      { "tag_name": "v9.9.9", "html_url": "https://github.com/acme/rdpm/releases/tag/v9.9.9", "draft": true, "prerelease": false },
      { "tag_name": "v8.0.0", "html_url": "https://evil.example/acme/rdpm/releases/tag/v8.0.0", "draft": false, "prerelease": false },
      { "tag_name": "not-a-version", "html_url": "https://github.com/acme/rdpm/releases/tag/x", "draft": false, "prerelease": false }
    ]
    """;

    private static UpdateInfo? Newest(string current) =>
        new UpdateCheck("acme/rdpm").Newest(JsonDocument.Parse(Releases).RootElement, current);

    [Theory]
    [InlineData("0.4.0-preview", "99.0.0-preview")] // a preview build is offered previews
    [InlineData("0.4.0", "0.4.1")]                 // a release build only releases
    [InlineData("0.4.1", null)]
    [InlineData("99.0.0-preview", null)]
    [InlineData("dev", null)]
    public void OffersOnlyANewerRelease_OfThisRepository(string current, string? expected) =>
        Assert.Equal(expected, Newest(current)?.Version);

    [Theory]
    [InlineData("0.4.0", "0.4.0-preview", 1)]
    [InlineData("v0.4.0", "0.4.0", 0)]
    [InlineData("0.10.0", "0.9.0", 1)]
    [InlineData("1.0.0-beta", "1.0.0-alpha", 1)]
    public void Versions_CompareAsReleasesAndPreviews(string a, string b, int sign)
    {
        Assert.True(AppVersion.TryParse(a, out var left));
        Assert.True(AppVersion.TryParse(b, out var right));
        Assert.Equal(sign, Math.Sign(left.CompareTo(right)));
    }

    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string Setup = "https://github.com/acme/rdpm/releases/download/v2.0.0/RDPManager-2.0.0-setup.exe";

    private static string Release(string name = "RDPManager-2.0.0-setup.exe", string address = Setup, long size = 10, string digest = "sha256:" + Hash) => $$"""
    [{ "tag_name": "v2.0.0", "html_url": "https://github.com/acme/rdpm/releases/tag/v2.0.0", "draft": false, "prerelease": false,
       "assets": [{ "name": "{{name}}", "browser_download_url": "{{address}}", "size": {{size}}, "digest": "{{digest}}" }] }]
    """;

    private static UpdateInfo Find(string release) => new UpdateCheck("acme/rdpm").Newest(JsonDocument.Parse(release).RootElement, "1.0.0")!;

    [Fact]
    public void TheSetup_IsTakenOnlyFromThisRelease_AndWithAChecksum()
    {
        Assert.Equal(new UpdatePackage(new Uri(Setup), 10, Hash), Find(Release()).Package);
        string[] refused =
        [
            Release(name: "RDPManager-2.0.0-win-x64.zip"),
            Release(name: "RDPManager-1.9.0-setup.exe"),
            Release(address: "https://github.com/other/rdpm/releases/download/v2.0.0/RDPManager-2.0.0-setup.exe"),
            Release(address: "https://github.com/acme/rdpm/releases/download/v1.9.0/RDPManager-2.0.0-setup.exe"),
            Release(address: Setup.Replace("https:", "http:", StringComparison.Ordinal)),
            Release(address: "https://evil.example/acme/rdpm/releases/download/v2.0.0/RDPManager-2.0.0-setup.exe"),
            Release(size: 0),
            Release(size: 1L << 40),
            Release(digest: "md5:0123"),
            Release(digest: "sha256:" + Hash.Replace('0', 'x')),
            Release().Replace("\"digest\"", "\"none\"", StringComparison.Ordinal),
        ];
        Assert.All(refused, r => Assert.Null(Find(r).Package)); // the page is offered instead
    }

    /// <summary>GitHub: the list of releases, and the setup.</summary>
    private sealed class FakeGitHub(string releases, byte[]? setup = null, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = [];

        /// <summary>The download stops here until released.</summary>
        public Task Hold { get; set; } = Task.CompletedTask;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!);
            if (request.RequestUri!.Host == "api.github.com")
            {
                return new HttpResponseMessage(status) { Content = new StringContent(releases) };
            }

            await Hold.WaitAsync(cancellationToken);
            return setup is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(setup) };
        }
    }

    /// <summary>The app with a newer release waiting for it, as installed by the setup.</summary>
    private sealed class Waiting : IDisposable
    {
        public Waiting(byte[]? served = null, bool installed = true)
        {
            var newer = Release(name: "RDPManager-99.0.0-setup.exe", address: Setup, size: Content.Length, digest: "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Content)))
                .Replace("v2.0.0", "v99.0.0", StringComparison.Ordinal).Replace("RDPManager-2.0.0", "RDPManager-99.0.0", StringComparison.Ordinal);
            GitHub = new FakeGitHub(newer, served ?? Content);
            ViewModel = new MainViewModel(Context.Library, Context.Settings, Context.Dialogs, Context.Paths)
            {
                Updates = new UpdateCheck("acme/rdpm", GitHub),
                UpdateInstaller = installed ? new UpdateInstaller(Context.Paths.UpdateDirectory, GitHub) { Launch = Started.Add } : null,
            };
            Assert.Equal(string.Empty, ViewModel.CheckForUpdatesNowAsync().GetAwaiter().GetResult());
            Assert.Equal("RDPManager 99.0.0", ViewModel.UpdateTitle);
        }

        public static byte[] Content { get; } = Encoding.UTF8.GetBytes(new string('s', 300_000));

        public TestContext Context { get; } = new();

        public FakeGitHub GitHub { get; }

        public MainViewModel ViewModel { get; }

        public List<ProcessStartInfo> Started { get; } = [];

        public string File => Path.Combine(Context.Paths.UpdateDirectory, "RDPManager-99.0.0-setup.exe");

        public void Click()
        {
            var running = ViewModel.RunUpdateCommand.ExecuteAsync(null);
            Pump(() => running.IsCompleted);
        }

        public static void Pump(Func<bool> until)
        {
            var end = Environment.TickCount64 + 10_000;
            while (!until() && Environment.TickCount64 < end)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(5);
            }

            Dispatcher.UIThread.RunJobs();
            Assert.True(until());
        }

        public void Dispose() => Context.Dispose();
    }

    [AvaloniaFact]
    public void TwoClicks_DownloadTheUpdate_AndRestartIntoIt()
    {
        using var app = new Waiting();
        var window = new MainWindow { DataContext = app.ViewModel, Width = 1280, Height = 800 };
        window.Show();
        Assert.True(window.UpdateButton.IsVisible);
        window.UpdateButton.Flyout!.ShowAt(window.UpdateButton);
        Assert.Equal("Update", app.ViewModel.UpdateActionText);
        Snapshots.Save(window, "update-available");
        var hold = new TaskCompletionSource();
        app.GitHub.Hold = hold.Task;

        var running = app.ViewModel.RunUpdateCommand.ExecuteAsync(null);
        Waiting.Pump(() => app.ViewModel.IsDownloadingUpdate);
        app.ViewModel.UpdateProgress = 43;
        Assert.Equal("Downloading  ·  43 %", app.ViewModel.UpdateText);
        Snapshots.Save(window, "update-downloading");
        hold.SetResult();
        Waiting.Pump(() => running.IsCompleted);
        Assert.Equal("Ready to install", app.ViewModel.UpdateText);
        Assert.Equal("Restart", app.ViewModel.UpdateActionText);
        Snapshots.Save(window, "update-ready");
        Snapshots.Save(ShowAbout(app), "update-settings");
        Assert.Equal(Waiting.Content, File.ReadAllBytes(app.File));
        Assert.Empty(app.Started); // nothing starts by itself

        var closed = false;
        window.Closed += (_, _) => closed = true;
        app.Click();
        Waiting.Pump(() => closed);
        var setup = Assert.Single(app.Started);
        Assert.Equal(app.File, setup.FileName);
        Assert.Equal(["/SILENT", "/NORESTART", $"/WAITPID={Environment.ProcessId}", "/STARTAPP=1"], setup.ArgumentList);
    }

    private static SettingsWindow ShowAbout(Waiting app)
    {
        var settings = new SettingsViewModel(app.Context.Settings.Current, app.Context.Paths, app.ViewModel) { SelectedSection = SettingsViewModel.AboutSection };
        var window = new SettingsWindow { DataContext = settings };
        window.Show();
        return window;
    }

    [AvaloniaFact]
    public void WithoutAnUpdate_TheTitleBarHasNoButton()
    {
        using var context = new TestContext();
        var window = new MainWindow { DataContext = context.ViewModel };
        window.Show();
        Assert.False(window.UpdateButton.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void AnotherFileThanAnnounced_IsNeverStarted()
    {
        using var app = new Waiting(served: Encoding.UTF8.GetBytes(new string('x', Waiting.Content.Length)));
        app.Click();
        Assert.Equal("Checksum mismatch", app.ViewModel.UpdateError);
        Assert.Equal("Update", app.ViewModel.UpdateActionText);
        Assert.Empty(Directory.GetFiles(app.Context.Paths.UpdateDirectory));

        using var changed = new Waiting();
        changed.Click();
        File.WriteAllBytes(changed.File, new byte[Waiting.Content.Length]); // after the download
        changed.Click();
        Assert.Equal("Update not started", changed.ViewModel.UpdateError);
        Assert.Empty(changed.Started);
        changed.Click(); // downloads it again
        changed.Click();
        Assert.Single(changed.Started);
    }

    [AvaloniaFact]
    public void CancelledDownload_LeavesNothing_AndCanBeRepeated()
    {
        using var app = new Waiting();
        app.GitHub.Hold = new TaskCompletionSource().Task;
        var running = app.ViewModel.RunUpdateCommand.ExecuteAsync(null);
        Waiting.Pump(() => app.ViewModel.IsDownloadingUpdate);
        app.ViewModel.RunUpdateCancelCommand.Execute(null);
        Waiting.Pump(() => running.IsCompleted);
        Assert.True(app.ViewModel.HasUpdate);
        Assert.Null(app.ViewModel.UpdateError);
        Assert.Empty(Directory.GetFiles(app.Context.Paths.UpdateDirectory));

        app.GitHub.Hold = Task.CompletedTask;
        app.Click();
        Assert.Equal("Restart", app.ViewModel.UpdateActionText);

        // Not restarted: the next start needs no second download.
        var again = new UpdateInstaller(app.Context.Paths.UpdateDirectory, new FakeGitHub("[]"));
        var file = again.DownloadAsync(app.ViewModel.AvailableUpdate!, new Progress<int>(), CancellationToken.None);
        Waiting.Pump(() => file.IsCompleted);
        Assert.Equal(app.File, file.Result);
    }

    [AvaloniaFact]
    public void TheUnzippedApp_OnlyGetsTheLink()
    {
        using var app = new Waiting(installed: false);
        Assert.Equal("Download", app.ViewModel.UpdateActionText);
        app.Click();
        Assert.Equal("https://github.com/acme/rdpm/releases/tag/v99.0.0", Assert.Single(app.Context.Dialogs.OpenedLinks).AbsoluteUri);
        Assert.Equal("https://api.github.com/repos/acme/rdpm/releases?per_page=20", Assert.Single(app.GitHub.Asked).AbsoluteUri);
    }

    [Fact]
    public void OldSetups_AreRemoved_NewerOnesStay()
    {
        using var context = new TestContext();
        Directory.CreateDirectory(context.Paths.UpdateDirectory);
        foreach (var name in new[] { "RDPManager-1.0.0-setup.exe", "RDPManager-1.1.0-setup.exe", "RDPManager-1.2.0-setup.exe", "RDPManager-1.2.0-setup.exe.part" })
        {
            File.WriteAllText(Path.Combine(context.Paths.UpdateDirectory, name), "x");
        }

        new UpdateInstaller(context.Paths.UpdateDirectory).CleanUp("1.1.0");
        Assert.Equal("RDPManager-1.2.0-setup.exe", Path.GetFileName(Assert.Single(Directory.GetFiles(context.Paths.UpdateDirectory))));
    }

    [AvaloniaFact]
    public void GitHubUnreachable_IsSaidPlainly()
    {
        using var ctx = new TestContext();
        var vm = new MainViewModel(ctx.Library, ctx.Settings, ctx.Dialogs, ctx.Paths)
        {
            Updates = new UpdateCheck("acme/rdpm", new FakeGitHub("rate limited", status: HttpStatusCode.Forbidden)),
        };

        Assert.Equal("GitHub unreachable", vm.CheckForUpdatesNowAsync().GetAwaiter().GetResult());
        Assert.False(vm.HasUpdate);
    }

    [AvaloniaFact]
    public void UpToDate_IsNotAskedAgainToday()
    {
        using var ctx = new TestContext();
        var vm = new MainViewModel(ctx.Library, ctx.Settings, ctx.Dialogs, ctx.Paths) { Updates = new UpdateCheck("acme/rdpm", new FakeGitHub("[]")) };
        Assert.Equal("Up to date", vm.CheckForUpdatesNowAsync().GetAwaiter().GetResult());
        Assert.NotNull(ctx.Settings.Current.LastUpdateCheck);
    }
}
