using CommunityToolkit.Mvvm.Input;
using RDPManager.Core.Connections;
using RDPManager.Desktop.Services;
using RDPManager.Storage;
using Serilog;

namespace RDPManager.Desktop.ViewModels;

// Library files, settings, import and recovery.
public sealed partial class MainViewModel
{
    /// <summary>Exports folders and connections as plain JSON, for another PC or Windows account. Contains no passwords.</summary>
    [RelayCommand]
    private async Task ExportLibraryAsync()
    {
        var path = await _dialogs.PickSaveFileAsync("Export library", $"rdpmanager-library-{DateTime.Now:yyyyMMdd}.json");
        if (path is null)
        {
            return;
        }

        try
        {
            var export = Library;
            await File.WriteAllBytesAsync(path, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(export, StorageJson.Options));
            await _dialogs.ShowMessageAsync(
                "Library exported",
                $"Connections: {export.Connections.Count}, folders: {export.Folders.Count}\n{path}\n\nNot encrypted: computer and user names, no passwords");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Export failed", ex.Message);
        }
    }

    /// <summary>Imports an exported library: adds folders and connections that don't exist yet.</summary>
    [RelayCommand]
    private async Task ImportLibraryAsync()
    {
        if (!EnsureWritable())
        {
            return;
        }

        var paths = await _dialogs.PickOpenFilesAsync("Import connections");
        if (paths.Count == 0)
        {
            return;
        }

        try
        {
            var rdpFiles = paths.Where(p => p.EndsWith(RdpExtension, StringComparison.OrdinalIgnoreCase)).ToList();
            if (rdpFiles.Count > 0)
            {
                await ImportRdpFilesAsync(rdpFiles);
            }

            if (paths.Except(rdpFiles).FirstOrDefault() is not { } path)
            {
                return;
            }

            var imported = AtomicJsonFile.Decode<LibraryData>(await File.ReadAllBytesAsync(path), ImportFormat, out _);
            var folderIds = Library.Folders.Select(f => f.Id).ToHashSet();
            var connectionIds = Library.Connections.Select(c => c.Id).ToHashSet();
            var newFolders = imported.Folders.Where(f => !folderIds.Contains(f.Id)).ToList();
            var newConnections = imported.Connections.Where(c => !connectionIds.Contains(c.Id)).ToList();
            if (!await _dialogs.ConfirmAsync(
                    "Import library",
                    $"Connections: {newConnections.Count}, folders: {newFolders.Count}",
                    "Import"))
            {
                return;
            }

            TryUpdateLibrary(l => l with { Folders = [.. l.Folders, .. newFolders], Connections = [.. l.Connections, .. newConnections] });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            await _dialogs.ShowMessageAsync("Import failed", ex.Message);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            await _dialogs.ShowMessageAsync("Import failed", "Encrypted for another Windows account or PC");
        }
    }

    /// <summary>Exports of older versions are brought up to date; nothing is deleted from Windows Credential Manager.</summary>
    private static readonly DocumentFormat ImportFormat = new(StorageJson.Options) { Migrate = d => LibraryMigration.Apply(d, _ => { }) };

    [RelayCommand]
    private async Task OpenSettingsAsync()
    {
        var vm = new SettingsViewModel(_settings.Current, _paths, this);
        await _dialogs.ShowSettingsAsync(vm);
        if (vm.Result is { } change)
        {
            try
            {
                _settings.Update(change);
                ThemeManager.Apply(_settings.Current.Theme);
                RebuildLibrary();
                await ApplyCyberArkSettingAsync();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Log.Error(ex, "Saving settings failed");
                await _dialogs.ShowMessageAsync("Settings not saved", ex.Message);
            }
        }
    }

    public void RememberPanelWidth(double width)
    {
        if (Math.Abs(width - _settings.Current.LibraryPaneWidth) < 1)
        {
            return;
        }

        try
        {
            _settings.UpdateDeferred(s => s with { LibraryPaneWidth = Math.Round(width) });
        }
        catch (InvalidOperationException ex)
        {
            Log.Warning(ex, "Could not save the panel width");
        }
    }

    [RelayCommand]
    private async Task RestoreBackupAsync()
    {
        var restored = _library.TryRestoreLatestBackup();
        await _dialogs.ShowMessageAsync(
            "Restore backup",
            restored ? "Library restored" : "No usable backup");
        RebuildLibrary();
    }

    [RelayCommand]
    private async Task StartFreshAsync()
    {
        if (await _dialogs.ConfirmAsync(
                "New library",
                "Unreadable file kept",
                "Create"))
        {
            _library.StartFresh();
            RebuildLibrary();
        }
    }

    [RelayCommand]
    private void OpenDataFolder() => _dialogs.OpenFolder(_paths.DataRoot);

    [RelayCommand]
    private void OpenLogFolder() => _dialogs.OpenFolder(_paths.LogDirectory);
}
