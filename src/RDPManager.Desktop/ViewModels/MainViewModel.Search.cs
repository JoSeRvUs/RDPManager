using CommunityToolkit.Mvvm.Input;
using RDPManager.Core.Connections;

namespace RDPManager.Desktop.ViewModels;

// The field above the tree: search and quick connect.
public sealed partial class MainViewModel
{
    partial void OnSearchTextChanged(string value) => RebuildSearchResults();

    [RelayCommand]
    private void Search()
    {
        if (!IsFullScreen)
        {
            IsLibraryVisible = true;
            SearchRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private void RebuildSearchResults()
    {
        var items = new List<SearchResultViewModel>();
        var text = SearchText.Trim();
        var terms = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length > 0)
        {
            items.AddRange(EnumerateConnectionNodes(RootNodes)
                .Where(node => terms.All(t => Matches(node.Entry, node.FolderPath, t)))
                .Select(SearchResultViewModel.ForConnection));
            if (HostAddress.Parse(text) is not null && !Library.Connections.Any(c => string.Equals(c.Name, text, StringComparison.OrdinalIgnoreCase)))
            {
                var throughCyberArk = CanUseCyberArkForServers && ServersUseCyberArk;
                items.Add(SearchResultViewModel.ForHost(text, throughCyberArk ? AppDefaults.CyberArk?.DisplayNameOn(text) : null));
                if (throughCyberArk)
                {
                    items.Add(SearchResultViewModel.ForHostDirectly(text));
                }
            }
        }

        SearchResults.ReplaceAll(items);
        SelectedSearchResult = items.FirstOrDefault();
        OnPropertyChanged(nameof(ShowNoMatches));
        OnPropertyChanged(nameof(ShowEmptyLibrary));
        OnPropertyChanged(nameof(PanelCountText));
    }

    private static bool Matches(ConnectionEntry entry, string folderPath, string term) =>
        entry.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)
        || entry.Host.Contains(term, StringComparison.OrdinalIgnoreCase)
        || (entry.UserName?.Contains(term, StringComparison.CurrentCultureIgnoreCase) ?? false)
        || folderPath.Contains(term, StringComparison.CurrentCultureIgnoreCase)
        || entry.Tags.Any(tag => tag.Contains(term, StringComparison.CurrentCultureIgnoreCase));

    public void MoveSearchSelection(int delta)
    {
        if (SearchResults.Count == 0)
        {
            return;
        }

        var index = SelectedSearchResult is null ? -1 : SearchResults.IndexOf(SelectedSearchResult);
        SelectedSearchResult = SearchResults[Math.Clamp(index + delta, 0, SearchResults.Count - 1)];
    }

    [RelayCommand]
    private async Task OpenSearchResultAsync(SearchResultViewModel? item)
    {
        item ??= SelectedSearchResult;
        if (item is null)
        {
            return;
        }

        if (item.Host is { } host)
        {
            SearchText = string.Empty;
            await ConnectToHostAsync(host, item.Directly);
        }
        else if (item.Node is { } node)
        {
            await ConnectAsync(node);
        }
    }

    /// <summary>From a search result back to the tree, open at its place. Without a search the tree stays as it is.</summary>
    [RelayCommand]
    private void ShowInTree(ConnectionNodeViewModel? node)
    {
        if (IsSearching && node is not null)
        {
            SearchText = string.Empty;
            Reveal(node.Entry);
        }
    }

    [RelayCommand]
    private async Task EditSearchResultAsync(SearchResultViewModel? item)
    {
        item ??= SelectedSearchResult;
        if (item?.Node is { } node && EnsureWritable())
        {
            ShowInTree(node);
            await EditConnectionAsync(node.Entry);
        }
    }

    public async Task ConnectToHostAsync(string text, bool directly = false)
    {
        if (HostAddress.Parse(text) is not { } target)
        {
            return;
        }

        var entry = Library.Connections.FirstOrDefault(c => !directly &&
                        string.Equals(c.Host, target.Host, StringComparison.OrdinalIgnoreCase) && c.Port == target.Port)
                    ?? new ConnectionEntry
                    {
                        Id = Guid.NewGuid(),
                        Name = target.Port == ConnectionEntry.DefaultRdpPort ? target.Host : $"{target.Host}:{target.Port}",
                        Host = target.Host,
                        Port = target.Port,
                        Icon = ConnectionIcon.Flash,
                        Overrides = new ConnectionSettings { CyberArk = directly ? CyberArkAccess.NotUsed : null },
                    };
        Reveal(entry);
        await ConnectEntryAsync(entry, reuse: null);
    }
}
