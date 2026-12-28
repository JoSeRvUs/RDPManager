using CommunityToolkit.Mvvm.Input;
using RDPManager.Core.Connections;
using Serilog;

namespace RDPManager.Desktop.ViewModels;

// Adding, changing, moving and deleting connections and folders.
public sealed partial class MainViewModel
{
    private Guid? TargetFolderId(object? parameter) => parameter switch
    {
        FolderNodeViewModel f => f.Folder.Id,
        ConnectionNodeViewModel c => c.Entry.FolderId,
        _ => SelectedNode switch
        {
            FolderNodeViewModel f => f.Folder.Id,
            ConnectionNodeViewModel c => c.Entry.FolderId,
            _ => null,
        },
    };

    [RelayCommand]
    private async Task NewConnectionAsync(object? parameter)
    {
        if (!EnsureWritable())
        {
            return;
        }

        var editor = OfferCyberArk(new ConnectionEditorViewModel(Library, AppDefaults, null, TargetFolderId(parameter)));
        if (await _dialogs.EditConnectionAsync(editor) && editor.Result is { } entry)
        {
            SaveConnection(entry);
        }
    }

    [RelayCommand]
    private async Task NewFolderAsync(object? parameter)
    {
        if (!EnsureWritable())
        {
            return;
        }

        var editor = OfferCyberArk(new FolderEditorViewModel(Library, AppDefaults, null, TargetFolderId(parameter)));
        if (await _dialogs.EditFolderAsync(editor) && editor.Result is { } folder)
        {
            if (folder.ParentId is { } parent)
            {
                _expandedFolders.Add(parent);
            }

            TryUpdateLibrary(l => l with { Folders = [.. l.Folders, folder] });
        }
    }

    [RelayCommand]
    private async Task EditAsync(LibraryNodeViewModel? node)
    {
        node ??= SelectedNode;
        if (!EnsureWritable())
        {
            return;
        }

        switch (node)
        {
            case ConnectionNodeViewModel { IsLocal: true } c:
                await EditConnectionAsync(c.Entry);
                break;
            case FolderNodeViewModel f:
                var editor = OfferCyberArk(new FolderEditorViewModel(Library, AppDefaults, f.Folder, null));
                if (await _dialogs.EditFolderAsync(editor) && editor.Result is { } folder)
                {
                    TryUpdateLibrary(l => l with { Folders = l.Folders.Select(x => x.Id == folder.Id ? folder : x).ToList() });
                }

                break;
        }
    }

    private ConnectionEditorViewModel OfferCyberArk(ConnectionEditorViewModel editor)
    {
        OfferCyberArk(editor.Overrides);
        return editor;
    }

    private FolderEditorViewModel OfferCyberArk(FolderEditorViewModel editor)
    {
        OfferCyberArk(editor.Overrides);
        return editor;
    }

    private void OfferCyberArk(SettingsOverridesViewModel overrides)
    {
        if (CanUseCyberArkForServers)
        {
            overrides.OfferCyberArk(_cyberArkAccountList, IsCyberArkSignedIn);
        }
    }

    private async Task EditConnectionAsync(ConnectionEntry entry)
    {
        var editor = OfferCyberArk(new ConnectionEditorViewModel(Library, AppDefaults, entry, null));
        if (await _dialogs.EditConnectionAsync(editor) && editor.Result is { } updated)
        {
            SaveConnection(updated);
        }
    }

    private void SaveConnection(ConnectionEntry entry)
    {
        if (entry.FolderId is { } folderId)
        {
            ExpandPathTo(folderId);
        }

        TryUpdateLibrary(l =>
        {
            var exists = l.Connections.Any(x => x.Id == entry.Id);
            var connections = exists ? l.Connections.Select(x => x.Id == entry.Id ? entry : x).ToList() : [.. l.Connections, entry];
            return l with { Connections = connections };
        });
    }

    [RelayCommand]
    private void Duplicate(ConnectionNodeViewModel? node)
    {
        node ??= SelectedNode as ConnectionNodeViewModel;
        if (node is not { IsLocal: true } || !EnsureWritable())
        {
            return;
        }

        var copy = node.Entry with { Id = Guid.NewGuid(), Name = node.Entry.Name + " (copy)", IsFavorite = false };
        TryUpdateLibrary(l => l with { Connections = [.. l.Connections, copy] });
    }

    [RelayCommand]
    private void ToggleFavorite(ConnectionNodeViewModel? node)
    {
        node ??= SelectedNode as ConnectionNodeViewModel;
        if (node is not { IsLocal: true } || !EnsureWritable())
        {
            return;
        }

        PatchConnection(node.Entry with { IsFavorite = !node.Entry.IsFavorite });
        RefreshFavoriteRows();
    }

    /// <summary>
    /// Small edits replace the record, update only the affected rows and save in the background: a full rebuild is slow in
    /// large libraries.
    /// </summary>
    private void PatchLibrary(Func<LibraryData, LibraryData> change, Action patchRows)
    {
        try
        {
            _patchingInPlace = true;
            _library.UpdateDeferred(change);
        }
        catch (InvalidOperationException ex)
        {
            Log.Error(ex, "Updating the library failed");
            _ = _dialogs.ShowMessageAsync("Changes not saved", ex.Message);
            return;
        }
        finally
        {
            _patchingInPlace = false;
        }

        patchRows();
    }

    private void PatchConnection(ConnectionEntry updated) =>
        PatchLibrary(
            l => l with { Connections = l.Connections.Select(x => x.Id == updated.Id ? updated : x).ToList() },
            () =>
            {
                foreach (var row in EnumerateConnectionNodes(RootNodes).Concat(Favorites.Children).Where(n => n.Entry.Id == updated.Id))
                {
                    row.Entry = updated;
                }

                foreach (var session in Sessions.Where(s => s.Entry.Id == updated.Id))
                {
                    session.Entry = updated;
                }
            });

    private void PatchFolder(Folder updated) =>
        PatchLibrary(
            l => l with { Folders = l.Folders.Select(x => x.Id == updated.Id ? updated : x).ToList() },
            () =>
            {
                foreach (var row in EnumerateFolderNodes(RootNodes).Where(n => n.Folder.Id == updated.Id))
                {
                    row.Folder = updated;
                }
            });

    private static IEnumerable<FolderNodeViewModel> EnumerateFolderNodes(IEnumerable<LibraryNodeViewModel> nodes)
    {
        foreach (var folder in nodes.OfType<FolderNodeViewModel>())
        {
            yield return folder;
            foreach (var child in EnumerateFolderNodes(folder.Children))
            {
                yield return child;
            }
        }
    }

    public void FlushStorage()
    {
        _library.Flush();
        _settings.Flush();
    }

    [RelayCommand]
    private async Task DeleteAsync(LibraryNodeViewModel? node)
    {
        node ??= SelectedNode;
        if (node is null or ConnectionNodeViewModel { IsLocal: false } || !EnsureWritable())
        {
            return;
        }

        switch (node)
        {
            case ConnectionNodeViewModel c:
                if (await _dialogs.ConfirmAsync("Delete connection", c.Entry.Name, "Delete", destructive: true))
                {
                    TryUpdateLibrary(l => l with { Connections = l.Connections.Where(x => x.Id != c.Entry.Id).ToList() });
                }

                break;

            case FolderNodeViewModel f:
                var message = f.Children.Count > 0
                    ? $"{f.Folder.Name}\nContents kept, moved up one level"
                    : f.Folder.Name;
                if (await _dialogs.ConfirmAsync("Delete folder", message, "Delete", destructive: true))
                {
                    var folder = f.Folder;
                    TryUpdateLibrary(l => l with
                    {
                        Folders = l.Folders.Where(x => x.Id != folder.Id)
                            .Select(x => x.ParentId == folder.Id ? x with { ParentId = folder.ParentId } : x).ToList(),
                        Connections = l.Connections
                            .Select(x => x.FolderId == folder.Id ? x with { FolderId = folder.ParentId } : x).ToList(),
                    });
                }

                break;
        }
    }
}
