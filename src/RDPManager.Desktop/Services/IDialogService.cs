using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Services;

/// <summary>
/// All dialogs are separate top-level windows: they may appear over a live session, in-window overlays may not
/// (airspace rule, UI-UX.md §2).
/// </summary>
public interface IDialogService
{
    Task<bool> EditConnectionAsync(ConnectionEditorViewModel viewModel);

    Task<bool> EditFolderAsync(FolderEditorViewModel viewModel);

    Task<bool> PromptCredentialsAsync(CredentialPromptViewModel viewModel);

    Task<bool> SignInToCyberArkAsync(CyberArkSignInViewModel viewModel);

    /// <summary>Asks for the CyberArk account of the user's servers; false when only closed.</summary>
    Task<bool> ChooseCyberArkAccountAsync(CyberArkAccountPromptViewModel viewModel);

    Task<string?> AskTextAsync(string title, string message, string placeholder);

    Task ShowSettingsAsync(SettingsViewModel viewModel);

    /// <summary>Our replacement for the Windows certificate warning; true = connect anyway.</summary>
    Task<bool> ConfirmServerIdentityAsync(ServerIdentityViewModel viewModel);

    /// <summary>Asks a question; <paramref name="destructive"/> = the answer deletes something, so the button is red.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive = false);

    Task ShowMessageAsync(string title, string message);

    void OpenFolder(string path);

    void OpenLink(Uri page);

    Task<string?> PickSaveFileAsync(string title, string suggestedFileName);

    Task<IReadOnlyList<string>> PickOpenFilesAsync(string title);
}
