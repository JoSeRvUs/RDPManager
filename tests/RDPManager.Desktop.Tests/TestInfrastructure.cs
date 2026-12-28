using Avalonia;
using Avalonia.Headless;
using RDPManager.Core.Connections;
using RDPManager.Desktop.Services;
using RDPManager.Desktop.ViewModels;
using RDPManager.Storage;

[assembly: AvaloniaTestApplication(typeof(RDPManager.Desktop.Tests.TestAppBuilder))]

namespace RDPManager.Desktop.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

internal sealed class FakeDialogs : IDialogService
{
    public List<string> Messages { get; } = [];

    public bool ConfirmResult { get; set; } = true;

    public Func<ConnectionEditorViewModel, bool>? OnEditConnection { get; set; }

    public Task<bool> EditConnectionAsync(ConnectionEditorViewModel viewModel) =>
        Task.FromResult(OnEditConnection?.Invoke(viewModel) ?? false);

    public Func<FolderEditorViewModel, bool>? OnEditFolder { get; set; }

    public Task<bool> EditFolderAsync(FolderEditorViewModel viewModel) =>
        Task.FromResult(OnEditFolder?.Invoke(viewModel) ?? false);

    public List<CredentialPromptViewModel> CredentialPrompts { get; } = [];

    /// <summary>Fills the sign-in prompt and returns true for "OK". Default: cancel.</summary>
    public Func<CredentialPromptViewModel, bool>? OnPromptCredentials { get; set; }

    public Task<bool> PromptCredentialsAsync(CredentialPromptViewModel viewModel)
    {
        CredentialPrompts.Add(viewModel);
        return Task.FromResult(OnPromptCredentials?.Invoke(viewModel) ?? false);
    }

    /// <summary>What the user does in the settings; true saves them.</summary>
    public Func<SettingsViewModel, bool>? OnSettings { get; set; }

    public Task ShowSettingsAsync(SettingsViewModel viewModel)
    {
        if (OnSettings?.Invoke(viewModel) == true)
        {
            viewModel.TryComplete();
        }

        return Task.CompletedTask;
    }

    public List<CyberArkSignInViewModel> CyberArkSignIns { get; } = [];

    /// <summary>The user name typed in the CyberArk sign-in; null cancels it.</summary>
    public string? CyberArkUser { get; set; } = "anna.berg@company.example";

    public string CyberArkTenant { get; set; } = "contoso";

    public async Task<bool> SignInToCyberArkAsync(CyberArkSignInViewModel viewModel)
    {
        CyberArkSignIns.Add(viewModel);
        if (CyberArkUser is null)
        {
            return false;
        }

        if (viewModel.CanEditTenant && string.IsNullOrWhiteSpace(viewModel.Tenant))
        {
            viewModel.Tenant = CyberArkTenant;
        }

        viewModel.UserName = CyberArkUser;
        return await viewModel.SignInAsync();
    }

    public List<CyberArkAccountPromptViewModel> AccountPrompts { get; } = [];

    /// <summary>What the user does when asked for a CyberArk account; true decides it. Default: closes the dialog.</summary>
    public Func<CyberArkAccountPromptViewModel, bool>? OnChooseAccount { get; set; }

    public Task<bool> ChooseCyberArkAccountAsync(CyberArkAccountPromptViewModel viewModel)
    {
        AccountPrompts.Add(viewModel);
        return Task.FromResult(OnChooseAccount?.Invoke(viewModel) ?? false);
    }

    public List<string> TextQuestions { get; } = [];

    public string? TextAnswer { get; set; }

    public Task<string?> AskTextAsync(string title, string message, string placeholder)
    {
        TextQuestions.Add(message);
        return Task.FromResult(TextAnswer);
    }

    public bool ServerIdentityResult { get; set; }

    public List<ServerIdentityViewModel> IdentityPrompts { get; } = [];

    public bool RememberIdentity { get; set; }

    public Task<bool> ConfirmServerIdentityAsync(ServerIdentityViewModel viewModel)
    {
        IdentityPrompts.Add(viewModel);
        viewModel.RememberChoice = RememberIdentity;
        return Task.FromResult(ServerIdentityResult);
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive = false)
    {
        Messages.Add(title);
        Questions.Add(message);
        return Task.FromResult(ConfirmResult);
    }

    public Task ShowMessageAsync(string title, string message)
    {
        Messages.Add(title);
        return Task.CompletedTask;
    }

    public void OpenFolder(string path)
    {
    }

    public List<Uri> OpenedLinks { get; } = [];

    public void OpenLink(Uri page) => OpenedLinks.Add(page);

    public string? SaveFilePath { get; set; }

    public IReadOnlyList<string> OpenFilePaths { get; set; } = [];

    public List<string> Questions { get; } = [];

    public Task<string?> PickSaveFileAsync(string title, string suggestedFileName) => Task.FromResult(SaveFilePath);

    public Task<IReadOnlyList<string>> PickOpenFilesAsync(string title) => Task.FromResult(OpenFilePaths);
}

/// <summary>A MainViewModel over temp-directory stores (encrypted, as in the app) with fake dialogs.</summary>
internal sealed class TestContext : IDisposable
{
    public TestContext(LibraryData? library = null, SessionServices? services = null)
    {
        Root = Path.Combine(Path.GetTempPath(), "rdpm-ui-" + Guid.NewGuid().ToString("N"));
        Paths = new AppDataPaths(Root, Path.Combine(Root, "logs"));
        Library = new JsonDocumentStore<LibraryData>(Paths.LibraryFile, Paths.BackupDirectory, LibraryData.Empty, LibraryMigration.Format);
        Settings = new JsonDocumentStore<AppSettings>(Paths.SettingsFile, Paths.BackupDirectory, new AppSettings(), StorageJson.Encrypted);
        Library.Load();
        Settings.Load();
        if (library is not null)
        {
            Library.Update(_ => library);
        }

        ViewModel = new MainViewModel(Library, Settings, Dialogs, Paths, services);
    }

    public string Root { get; }

    public AppDataPaths Paths { get; }

    public JsonDocumentStore<LibraryData> Library { get; }

    public JsonDocumentStore<AppSettings> Settings { get; }

    public FakeDialogs Dialogs { get; } = new();

    public MainViewModel ViewModel { get; }

    public static LibraryData SampleLibrary()
    {
        var infra = Guid.NewGuid();
        return new LibraryData
        {
            Folders = [new Folder { Id = infra, Name = "Infrastructure", Color = "#107C10", Overrides = new ConnectionSettings { RedirectPrinters = true } }],
            Connections =
            [
                new ConnectionEntry { Id = Guid.NewGuid(), Name = "DC01", Host = "dc01.corp", FolderId = infra, IsFavorite = true },
                new ConnectionEntry { Id = Guid.NewGuid(), Name = "Jump", Host = "jump.corp", Tags = ["jump"] },
            ],
        };
    }

    public void Dispose()
    {
        // A save may be running in the background: it ends here, before its folder goes.
        Library.Dispose();
        Settings.Dispose();
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }
    }
}

/// <summary>Pictures of windows as drawn, next to the tests (snapshots\*.png), to look at after a change.</summary>
internal static class Snapshots
{
    public static void Save(Avalonia.Controls.Window window, string name)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var directory = Path.Combine(AppContext.BaseDirectory, "snapshots");
        Directory.CreateDirectory(directory);
        using var frame = window.CaptureRenderedFrame();
#pragma warning disable CS0618
        frame?.Save(Path.Combine(directory, name + ".png"));
#pragma warning restore CS0618
    }
}
