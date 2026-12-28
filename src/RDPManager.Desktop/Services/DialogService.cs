using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;

namespace RDPManager.Desktop.Services;

public sealed class DialogService(Window owner) : IDialogService
{
    public Task<bool> EditConnectionAsync(ConnectionEditorViewModel viewModel) =>
        new ConnectionEditorWindow { DataContext = viewModel }.ShowDialog<bool>(owner);

    public Task<bool> EditFolderAsync(FolderEditorViewModel viewModel) =>
        new FolderEditorWindow { DataContext = viewModel }.ShowDialog<bool>(owner);

    public Task<bool> PromptCredentialsAsync(CredentialPromptViewModel viewModel) =>
        new CredentialPromptWindow { DataContext = viewModel }.ShowDialog<bool>(owner);

    public Task<bool> SignInToCyberArkAsync(CyberArkSignInViewModel viewModel) =>
        new CyberArkSignInWindow { DataContext = viewModel }.ShowDialog<bool>(owner);

    public Task<bool> ChooseCyberArkAccountAsync(CyberArkAccountPromptViewModel viewModel) =>
        new CyberArkAccountWindow { DataContext = viewModel }.ShowDialog<bool>(owner);

    public async Task<string?> AskTextAsync(string title, string message, string placeholder)
    {
        var window = new TextPromptWindow(title, message, placeholder);
        return await window.ShowDialog<bool>(owner) ? window.Answer : null;
    }

    public Task<bool> ConfirmServerIdentityAsync(ServerIdentityViewModel viewModel) =>
        new ServerIdentityWindow { DataContext = viewModel }.ShowDialog<bool>(owner);

    public Task ShowSettingsAsync(SettingsViewModel viewModel) =>
        new SettingsWindow { DataContext = viewModel }.ShowDialog<bool>(owner);

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive = false) =>
        new MessageWindow(title, message, confirmText, showCancel: true, destructive).ShowDialog<bool>(owner);

    public Task ShowMessageAsync(string title, string message) =>
        new MessageWindow(title, message, "OK", showCancel: false).ShowDialog<bool>(owner);

    public void OpenLink(Uri page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.Scheme == Uri.UriSchemeHttps)
        {
            using var _ = Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
        }
    }

    public void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    private static readonly FilePickerFileType JsonFiles = new("RDPManager library (*.json)") { Patterns = ["*.json"] };

    public async Task<string?> PickSaveFileAsync(string title, string suggestedFileName)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "json",
            FileTypeChoices = [JsonFiles],
        });
        return file?.TryGetLocalPath();
    }

    public async Task<IReadOnlyList<string>> PickOpenFilesAsync(string title)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Remote Desktop files and libraries") { Patterns = ["*.rdp", "*.json"] }],
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }
}
