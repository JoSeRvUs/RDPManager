using CommunityToolkit.Mvvm.Input;
using RDPManager.Core.Connections;
using RDPManager.Core.Sessions;
using RDPManager.Integrations.CyberArk;
using Serilog;

namespace RDPManager.Desktop.ViewModels;

/// <summary>
/// Which servers go through CyberArk and as whom (docs/CYBERARK.md §2): one account for the whole tree, and another way for a
/// single server.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>The user's own servers can go through CyberArk (its cloud gateway; PSM only knows its accounts).</summary>
    public bool CanUseCyberArkForServers => IsCyberArkEnabled && CyberArkRoute == CyberArkRoute.InfrastructureAccess;

    /// <summary>The account CyberArk signs in with on this connection; null when it doesn't go through CyberArk.</summary>
    internal CyberArkAccess? CyberArkAccessOf(ConnectionEntry entry)
    {
        if (entry.Credential.Source == CredentialSource.ProviderManaged
            || (entry.Overrides.CyberArk is { IsUsed: true } && Library.FindConnection(entry.Id) is null)) // a file from CyberArk's portal
        {
            return entry.Overrides.CyberArk;
        }

        return CanUseCyberArkForServers && Library.ResolveSettings(entry, AppDefaults).CyberArk is { IsUsed: true } access ? access : null;
    }

    private bool UsesCyberArk(ConnectionEntry entry) => CyberArkAccessOf(entry) is not null;

    public bool ServersUseCyberArk => AppDefaults.CyberArk is { IsUsed: true };

    /// <summary>The accounts to choose from for all servers; the one in use is marked.</summary>
    public IReadOnlyList<CyberArkOption> ServersAccounts
    {
        get
        {
            var current = Remembered(AppDefaults.CyberArk);
            var choices = CyberArkChoice.ForManyComputers(_cyberArkAccountList).ToList();
            if (current is not null && !choices.Any(c => c.IsFor(current)))
            {
                choices.Insert(0, new CyberArkChoice(current.DisplayName, current)); // signed out
            }

            return [.. choices.Select(c => new CyberArkOption(c.Text, c.Access! with { Network = current?.Network }, current is not null && c.IsFor(current)))];
        }
    }

    /// <summary>The account last used for all servers, also while the switch is off; null when there was none.</summary>
    private static CyberArkAccess? Remembered(CyberArkAccess? access) =>
        access is { IsUsed: true } or { AccountId: not null } ? access with { IsUsed = true } : null;

    [RelayCommand]
    private async Task ToggleServersCyberArkAsync()
    {
        if (ServersUseCyberArk)
        {
            SetServersAccess(AppDefaults.CyberArk! with { IsUsed = false });
        }
        else if (Remembered(AppDefaults.CyberArk) is { } account)
        {
            SetServersAccess(account);
        }
        else
        {
            if (await EnsureCyberArkSignInAsync(notice: null))
            {
                await ChooseCyberArkForServersAsync();
            }

            RaiseCyberArkState(); // the switch shows what was decided
        }
    }

    [RelayCommand]
    private void UseAccountForServers(CyberArkOption? option)
    {
        if (option?.Access is { } access)
        {
            SetServersAccess(access);
        }
    }

    private void SetServersAccess(CyberArkAccess access)
    {
        SaveSettings(s => s with { Defaults = s.Defaults with { CyberArk = access } });
        Log.Information("CyberArk: the servers of the library connect {Way}", access.IsUsed ? "through CyberArk" : "directly");
        RaiseCyberArkState();
        RebuildLibrary();
    }

    /// <summary>After a sign-in, until it is decided: should the user's own servers go through CyberArk, and as whom?</summary>
    private async Task AskAboutServersAsync()
    {
        if (CanUseCyberArkForServers && AppDefaults.CyberArk is null && Library.Connections.Count > 0 && _cyberArkAccountList.Any(a => a is { IsDomainAccount: true, IsLimitedToComputers: false }))
        {
            await ChooseCyberArkForServersAsync();
        }
    }

    private async Task ChooseCyberArkForServersAsync()
    {
        var prompt = new CyberArkAccountPromptViewModel(CyberArkChoice.ForManyComputers(_cyberArkAccountList), AppDefaults.CyberArk);
        if (await _dialogs.ChooseCyberArkAccountAsync(prompt) && prompt.Access is { } access)
        {
            SetServersAccess(access);
        }
    }

    internal void OfferCyberArkForServers(SettingsOverridesViewModel defaults) =>
        defaults.OfferCyberArk(_cyberArkAccountList, IsCyberArkSignedIn, forAllServers: true);

    /// <summary>The ways to connect to this one: the default, its own accounts, and directly.</summary>
    internal IReadOnlyList<CyberArkOption> WaysTo(ConnectionNodeViewModel node)
    {
        var entry = node.Entry;
        var own = entry.Overrides.CyberArk;
        var inherited = Library.ResolveSettings(entry with { Overrides = entry.Overrides with { CyberArk = null } }, AppDefaults).CyberArk;
        var usual = inherited is { IsUsed: true } ? inherited : null;
        var network = own?.Network ?? inherited?.Network;

        var ways = new List<CyberArkOption>
        {
            new($"Default ({usual?.DisplayNameOn(entry.Host) ?? "direct"})", null, own is null || (usual is null && !own.IsUsed), node),
        };
        foreach (var choice in CyberArkChoice.ForComputer(_cyberArkAccountList, entry.Host).Where(c => usual is null || !c.IsFor(usual) || own is not null && c.IsFor(own)))
        {
            ways.Add(new CyberArkOption(choice.Text, choice.Access! with { Network = network }, own is not null && choice.IsFor(own), node));
        }

        if (own is { IsUsed: true } && !ways.Any(w => w.IsSelected))
        {
            ways.Add(new CyberArkOption(own.DisplayNameOn(entry.Host), own, true, node)); // signed out, or no longer offered
        }

        if (usual is not null)
        {
            ways.Add(new CyberArkOption("Direct connection", CyberArkAccess.NotUsed, own is { IsUsed: false }, node));
        }

        return ways;
    }

    /// <summary>Connects this way now, and from now on: the choice belongs to the server until another one is made.</summary>
    [RelayCommand]
    private async Task ConnectAsAsync(CyberArkOption? option)
    {
        if (option?.Node is not { IsLocal: true } node)
        {
            return;
        }

        if (option.IsSelected)
        {
            await ConnectAsync(node);
            return;
        }

        if (!EnsureWritable())
        {
            return;
        }

        var open = Sessions.FirstOrDefault(s => s.Entry.Id == node.Entry.Id && s.State != SessionState.Closed);
        if (open is { IsConnected: true } or { IsConnecting: true }
            && !await _dialogs.ConfirmAsync("Reconnect", $"Open session: {node.Name}", "Reconnect"))
        {
            return;
        }

        ShowInTree(node);
        PatchConnection(node.Entry with { Overrides = node.Entry.Overrides with { CyberArk = option.Access } });
        if (Library.FindConnection(node.Entry.Id) is { } entry)
        {
            if (open is not null)
            {
                ForgetSignIn(open); // the password or file of the other way
                _cyberArkFiles.Remove(open.SessionId);
            }

            await ConnectEntryAsync(entry, open);
        }
    }

    /// <summary>
    /// With PSM the accounts CyberArk offers are what can be connected to, so they have a row of their own in the tree.
    /// </summary>
    private CyberArkNodeViewModel? BuildCyberArkNode(Dictionary<Guid, SessionState?> states)
    {
        _cyberArkAccounts.Clear();
        if (!IsCyberArkConfigured || CyberArkRoute != CyberArkRoute.SessionManager)
        {
            CyberArkNode = null;
            return null;
        }

        var node = new CyberArkNodeViewModel(this, isExpanded: !_expandedFolders.Contains(CollapsedMarker(CyberArkNodeViewModel.CyberArkId)))
        {
            Status = _cyberArkStatus,
            SignedInUser = _cyberArk is { IsSignedIn: true } client ? client.SignedInUser : null,
        };
        foreach (var account in _cyberArkAccountList.OrderBy(a => a.Address, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.UserName, StringComparer.CurrentCultureIgnoreCase))
        {
            var entry = EntryFor(account);
            _cyberArkAccounts[entry.Id] = account;
            node.Children.Add(new ConnectionNodeViewModel(this, entry, $"CyberArk{PathSeparator}{account.SafeName}", states.GetValueOrDefault(entry.Id)));
        }

        node.PlaceChildren();
        CyberArkNode = node;
        return node;
    }

    /// <summary>The root starts open; it is remembered when the user closes it.</summary>
    private static Guid CollapsedMarker(Guid id) => CyberArkNodeViewModel.StableId("collapsed:" + id);

    /// <summary>An account of a computer by the computer's name, one of a domain by its own.</summary>
    private static ConnectionEntry EntryFor(CyberArkAccount account)
    {
        var address = account.Address.Length > 0 ? account.Address : account.Name;
        return new ConnectionEntry
        {
            Id = CyberArkNodeViewModel.StableId("cyberark-account:" + account.Id),
            Name = account.IsDomainAccount ? account.DisplayName : address,
            Host = address,
            UserName = account.UserName,
            Overrides = new ConnectionSettings { CyberArk = CyberArkChoice.AccessWith(account) },
            Credential = CredentialReference.FromProvider,
            Tags = account.PlatformId is { } platform ? [account.SafeName, platform] : [account.SafeName],
        };
    }
}
