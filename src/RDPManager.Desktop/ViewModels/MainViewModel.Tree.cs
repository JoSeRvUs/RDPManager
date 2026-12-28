using CommunityToolkit.Mvvm.Input;
using RDPManager.Core.Connections;
using RDPManager.Core.Sessions;
using Serilog;

namespace RDPManager.Desktop.ViewModels;

// The library tree: folders, rows, renaming in place, drag and drop.
public sealed partial class MainViewModel
{
    private string FolderPath(Guid? folderId) => folderId is { } id && _folderPaths.TryGetValue(id, out var path) ? path : string.Empty;

    private void OnLibraryChanged()
    {
        if (_patchingInPlace)
        {
            return;
        }

        RebuildLibrary();
        foreach (var session in Sessions)
        {
            if (Library.FindConnection(session.Entry.Id) is { } updated)
            {
                session.Entry = updated;
            }
        }
    }

    private void RebuildLibrary()
    {
        _building = true;
        try
        {
            var library = Library;
            var states = SessionStates();
            _folderPaths = BuildFolderPaths(library);
            var folderNodes = library.Folders.ToDictionary(f => f.Id, f => new FolderNodeViewModel(this, f, _expandedFolders.Contains(f.Id)));

            RootNodes.Clear();
            var roots = new List<LibraryNodeViewModel>();
            foreach (var node in folderNodes.Values.OrderBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                if (node.Folder.ParentId is { } parentId && folderNodes.TryGetValue(parentId, out var parent))
                {
                    parent.Children.Add(node);
                }
                else
                {
                    roots.Add(node);
                }
            }

            foreach (var entry in library.Connections.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var node = new ConnectionNodeViewModel(this, entry, FolderPath(entry.FolderId), states.GetValueOrDefault(entry.Id));
                if (entry.FolderId is { } folderId && folderNodes.TryGetValue(folderId, out var folder))
                {
                    folder.Children.Add(node);
                }
                else
                {
                    roots.Add(node);
                }
            }

            foreach (var root in roots)
            {
                RootNodes.Add(root);
                root.PlaceChildren();
                CountConnections(root);
            }

            if (BuildCyberArkNode(states) is { } cyberArk)
            {
                RootNodes.Insert(0, cyberArk);
            }

            RebuildFavoriteChildren(states);
        }
        finally
        {
            _building = false;
        }

        RebuildRows();
        RebuildSearchResults();
        OnPropertyChanged(nameof(IsLibraryEmpty));
        OnPropertyChanged(nameof(ShowEmptyLibrary));
        OnPropertyChanged(nameof(LibraryCountText));
        OnPropertyChanged(nameof(PanelCountText));
        OnPropertyChanged(nameof(StorageProblem));
        OnPropertyChanged(nameof(HasStorageProblem));
    }

    private static Dictionary<Guid, string> BuildFolderPaths(LibraryData library)
    {
        var byId = library.Folders.ToDictionary(f => f.Id);
        var paths = new Dictionary<Guid, string>(byId.Count);
        foreach (var folder in library.Folders)
        {
            var names = new List<string>();
            var seen = new HashSet<Guid>();
            for (var current = folder; current is not null && seen.Add(current.Id);
                 current = current.ParentId is { } p && byId.TryGetValue(p, out var parent) ? parent : null)
            {
                names.Add(current.Name);
            }

            names.Reverse();
            paths[folder.Id] = string.Join(PathSeparator, names);
        }

        return paths;
    }

    /// <summary>Sets the connection counts of a folder and its subfolders; returns the number of connections below.</summary>
    private static int CountConnections(LibraryNodeViewModel node)
    {
        if (node is not FolderNodeViewModel folder)
        {
            return 1;
        }

        folder.ConnectionCount = folder.Children.Sum(CountConnections);
        return folder.ConnectionCount;
    }

    private void RebuildFavoriteChildren(Dictionary<Guid, SessionState?> states)
    {
        Favorites.Children.Clear();
        foreach (var entry in Library.Connections.Where(c => c.IsFavorite).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Favorites.Children.Add(new ConnectionNodeViewModel(this, entry, FolderPath(entry.FolderId), states.GetValueOrDefault(entry.Id)));
        }

        Favorites.PlaceChildren();
    }

    private void RebuildRows()
    {
        var rows = new List<LibraryNodeViewModel>(Library.Connections.Count + Library.Folders.Count + 8);
        if (Favorites.HasChildren)
        {
            AppendVisible(Favorites, rows);
        }

        foreach (var root in RootNodes)
        {
            AppendVisible(root, rows);
        }

        var selected = SelectedNode;
        Rows.ReplaceAll(rows);
        if (selected is not null)
        {
            SelectedNode = rows.FirstOrDefault(r => r.Id == selected.Id && r.Level == selected.Level && r.GetType() == selected.GetType());
        }
    }

    private static void AppendVisible(LibraryNodeViewModel node, List<LibraryNodeViewModel> rows)
    {
        rows.Add(node);
        if (node.IsExpanded)
        {
            foreach (var child in node.ChildNodes)
            {
                AppendVisible(child, rows);
            }
        }
    }

    /// <summary>Expand/collapse touches only the affected rows (no rebuild).</summary>
    internal void OnNodeExpandedChanged(LibraryNodeViewModel node)
    {
        if (node is FolderNodeViewModel or CyberArkNodeViewModel)
        {
            // The CyberArk row starts open, so its closed state is what is remembered.
            var (id, remember) = node is CyberArkNodeViewModel ? (CollapsedMarker(node.Id), !node.IsExpanded) : (node.Id, node.IsExpanded);
            var changed = remember ? _expandedFolders.Add(id) : _expandedFolders.Remove(id);
            if (changed && !_building)
            {
                SaveExpandedFolders();
            }
        }

        if (_building)
        {
            return;
        }

        var index = Rows.IndexOf(node);
        if (index < 0)
        {
            return;
        }

        if (node.IsExpanded)
        {
            var added = new List<LibraryNodeViewModel>();
            foreach (var child in node.ChildNodes)
            {
                AppendVisible(child, added);
            }

            Rows.InsertRange(index + 1, added);
        }
        else
        {
            Rows.RemoveRange(index + 1, SubtreeRowCount(index));
        }
    }

    /// <summary>Number of visible rows below the row at <paramref name="index"/> that belong to its subtree.</summary>
    private int SubtreeRowCount(int index)
    {
        var level = Rows[index].Level;
        var end = index + 1;
        while (end < Rows.Count && Rows[end].Level > level)
        {
            end++;
        }

        return end - index - 1;
    }

    private void RefreshFavoriteRows()
    {
        var hadRow = Rows.Count > 0 && ReferenceEquals(Rows[0], Favorites);
        var oldCount = hadRow ? 1 + SubtreeRowCount(0) : 0;
        RebuildFavoriteChildren(SessionStates());
        var rows = new List<LibraryNodeViewModel>();
        if (Favorites.HasChildren)
        {
            AppendVisible(Favorites, rows);
        }

        Rows.RemoveRange(0, oldCount);
        Rows.InsertRange(0, rows);
        Favorites.RefreshTheme();
        OnPropertyChanged(nameof(Favorites));
    }

    [RelayCommand]
    private void ToggleLibrary() => IsLibraryVisible = !IsLibraryVisible;

    private void SaveExpandedFolders()
    {
        try
        {
            var expanded = _expandedFolders.ToList();
            _settings.UpdateDeferred(s => s with { ExpandedFolders = expanded });
        }
        catch (InvalidOperationException ex)
        {
            Log.Warning(ex, "Could not save the open folders");
        }
    }

    [RelayCommand]
    private void ExpandAll() => SetExpandedEverywhere(true);

    [RelayCommand]
    private void CollapseAll() => SetExpandedEverywhere(false);

    private void SetExpandedEverywhere(bool expanded)
    {
        _building = true;
        try
        {
            foreach (var folder in EnumerateFolderNodes(RootNodes))
            {
                folder.IsExpanded = expanded;
            }
        }
        finally
        {
            _building = false;
        }

        SaveExpandedFolders();
        RebuildRows();
    }

    private void RefreshTheme()
    {
        foreach (var row in EnumerateAllNodes())
        {
            row.RefreshTheme();
        }

        RebuildSearchResults();
    }

    private IEnumerable<LibraryNodeViewModel> EnumerateAllNodes()
    {
        yield return Favorites;
        foreach (var child in Favorites.Children)
        {
            yield return child;
        }

        foreach (var node in Enumerate(RootNodes))
        {
            yield return node;
        }

        static IEnumerable<LibraryNodeViewModel> Enumerate(IEnumerable<LibraryNodeViewModel> nodes)
        {
            foreach (var node in nodes)
            {
                yield return node;
                foreach (var child in Enumerate(node.ChildNodes))
                {
                    yield return child;
                }
            }
        }
    }

    [RelayCommand]
    private void BeginRename(LibraryNodeViewModel? node)
    {
        node ??= SelectedNode;
        if (node is not (FolderNodeViewModel or ConnectionNodeViewModel { IsLocal: true }) || !EnsureWritable())
        {
            return;
        }

        node.RenameText = node.Name;
        node.IsRenaming = true;
    }

    public void CommitRename(LibraryNodeViewModel node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!node.IsRenaming)
        {
            return;
        }

        node.IsRenaming = false;
        var name = node.RenameText.Trim();
        if (name.Length == 0 || name == node.Name)
        {
            return;
        }

        switch (node)
        {
            case FolderNodeViewModel f:
                PatchFolder(f.Folder with { Name = name });
                break;
            case ConnectionNodeViewModel c:
                PatchConnection(c.Entry with { Name = name });
                break;
        }
    }

    public static void CancelRename(LibraryNodeViewModel node)
    {
        ArgumentNullException.ThrowIfNull(node);
        node.IsRenaming = false;
    }

    /// <summary>Can <paramref name="dragged"/> move into <paramref name="target"/> (null = top level)?</summary>
    public bool CanMove(LibraryNodeViewModel dragged, FolderNodeViewModel? target) => dragged switch
    {
        ConnectionNodeViewModel c => c.IsLocal && c.Entry.FolderId != target?.Folder.Id,
        FolderNodeViewModel f => target is null
            ? f.Folder.ParentId is not null
            : !Library.IsSameOrDescendant(f.Folder.Id, target.Folder.Id) && f.Folder.ParentId != target.Folder.Id,
        _ => false,
    };

    public void Move(LibraryNodeViewModel dragged, FolderNodeViewModel? target)
    {
        ArgumentNullException.ThrowIfNull(dragged);
        if (!CanMove(dragged, target) || !EnsureWritable())
        {
            return;
        }

        var targetId = target?.Folder.Id;
        if (targetId is { } id)
        {
            ExpandPathTo(id);
        }

        switch (dragged)
        {
            case ConnectionNodeViewModel c:
                TryUpdateLibrary(l => l with { Connections = l.Connections.Select(x => x.Id == c.Entry.Id ? x with { FolderId = targetId } : x).ToList() });
                break;
            case FolderNodeViewModel f:
                TryUpdateLibrary(l => l with { Folders = l.Folders.Select(x => x.Id == f.Folder.Id ? x with { ParentId = targetId } : x).ToList() });
                break;
        }
    }

    private void ExpandPathTo(Guid folderId)
    {
        foreach (var folder in Library.GetFolderChain(folderId))
        {
            _expandedFolders.Add(folder.Id);
        }

        SaveExpandedFolders();
    }

    /// <summary>Asks the view to scroll to a row.</summary>
    public event EventHandler<LibraryNodeViewModel>? RowRevealed;

    /// <summary>Opens the folders around a connection and selects it; a typed host has no place in the tree.</summary>
    private void Reveal(ConnectionEntry entry)
    {
        if (EnumerateConnectionNodes(RootNodes).FirstOrDefault(n => n.Entry.Id == entry.Id) is not { } node)
        {
            return;
        }

        for (var folder = node.Parent; folder is not null; folder = folder.Parent)
        {
            folder.IsExpanded = true;
        }

        SelectedNode = node;
        RowRevealed?.Invoke(this, node);
    }

    internal FolderNodeViewModel? FindFolderNode(Guid? id) =>
        id is null ? null : EnumerateFolderNodes(RootNodes).FirstOrDefault(f => f.Folder.Id == id);
}
