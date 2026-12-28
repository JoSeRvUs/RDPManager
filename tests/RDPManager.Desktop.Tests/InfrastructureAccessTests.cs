using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDPManager.Core.Connections;
using RDPManager.Desktop.Services;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using RDPManager.Integrations.CyberArk;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>Sessions through CyberArk's cloud gateway with a short-lived token, through the real app.</summary>
public sealed class InfrastructureAccessTests : IDisposable
{
    private static readonly CyberArkAccess VaultAccount = new() { AccountId = "12_9", UserName = "adm-berg", Domain = "corp.local" };

    private readonly Simulation _simulation = new();
    private readonly TestContext _context;

    public InfrastructureAccessTests()
    {
        _context = new TestContext(LibraryData.Empty, _simulation.Services);
        _context.Dialogs.OnPromptCredentials = _ => throw new InvalidOperationException("A CyberArk connection must never ask for a password.");
        _simulation.CyberArk.Accounts.Add(new CyberArkAccount("12_9", "adm-berg", "corp.local", "adm-berg", "Admins", "WIN-DOM-StandardAccounts"));
        _context.Settings.Update(s => s with { CyberArk = s.CyberArk with { Enabled = true, Tenant = "contoso" } });
    }

    private MainViewModel ViewModel => _context.ViewModel;

    private SessionViewModel Session => Assert.Single(ViewModel.Sessions);

    public void Dispose() => _context.Dispose();

    private static void Settle() => Dispatcher.UIThread.RunJobs();

    private void SignIn()
    {
        ViewModel.SignInToCyberArkCommand.Execute(null);
        Settle();
    }

    private ConnectionNodeViewModel Node(ConnectionEntry entry) =>
        ViewModel.RootNodes.OfType<FolderNodeViewModel>().SelectMany(f => f.Children).OfType<ConnectionNodeViewModel>().Single(n => n.Entry.Id == entry.Id);

    private void ConnectAs(ConnectionEntry entry, string way)
    {
        ViewModel.ConnectAsCommand.Execute(Node(entry).Ways.Single(w => w.Text.StartsWith(way, StringComparison.Ordinal)));
        Settle();
    }

    private ConnectionEntry AddToLibrary(CyberArkAccess? access, CyberArkAccess? folderAccess = null, string host = "app01.corp.local")
    {
        var folder = new Folder { Id = Guid.NewGuid(), Name = "Servers", Overrides = new ConnectionSettings { CyberArk = folderAccess } };
        var entry = new ConnectionEntry { Id = Guid.NewGuid(), Name = host.Split('.')[0], Host = host, FolderId = folder.Id, Overrides = new ConnectionSettings { CyberArk = access } };
        _context.Library.Update(l => l with { Folders = [.. l.Folders, folder], Connections = [.. l.Connections, entry] });
        Settle();
        return entry;
    }

    private void Connect(ConnectionEntry entry)
    {
        ViewModel.ConnectCommand.Execute(Node(entry));
        Settle();
    }

    private string WriteFile(string content, string name = "portal.rdp")
    {
        var path = Path.Combine(_context.Root, name);
        File.WriteAllText(path, content, Encoding.UTF8);
        return path;
    }

    [AvaloniaFact]
    public void AnAccountOfAComputer_ConnectsThroughTheGateway_WithItsToken()
    {
        SignIn();
        ConnectAs(AddToLibrary(access: null, host: "srv1.corp"), "admin on srv1.corp");
        _simulation.Engine.SignIn();
        Settle();

        Assert.Equal(new InfrastructureAccessTarget("srv1.corp", "12_1", "admin", null, null), Assert.Single(_simulation.CyberArk.Targets));
        var connection = _simulation.Engine.Connection!;
        Assert.Equal("contoso.rdp.cyberark.cloud", connection.Server);
        Assert.Equal("contoso.rdp.cyberark.cloud", connection.Settings.GatewayHost);
        Assert.Equal(443, connection.Settings.GatewayPort);
        Assert.Equal("/sso token1", connection.StartProgram);
        Assert.Contains("/a srv1.corp", connection.UserName, StringComparison.Ordinal);
        Assert.True(connection.SignInByTicket);
        Assert.False(connection.TrustServerIdentity); // the engine refuses a gateway Windows can't verify
        Assert.Equal(string.Empty, _simulation.Engine.Secret);
        Assert.Empty(_simulation.IdentityChecks); // nothing of this network is asked
        Assert.True(Session.IsConnected);
        Assert.Equal("CyberArk, contoso.rdp.cyberark.cloud", Session.RouteDetail);
        Assert.DoesNotContain("token1", connection.ToString(), StringComparison.Ordinal);
    }
    [AvaloniaFact]
    public void AfterTheSignIn_OneAnswerSendsEveryOwnServerThroughCyberArk()
    {
        var own = AddToLibrary(access: null);
        _context.Dialogs.OnChooseAccount = prompt =>
        {
            Assert.Equal(["adm-berg@corp.local  ·  Admins", "Temporary account"], prompt.Choices.Select(c => c.Text)); // not the accounts of single computers
            prompt.Network = " Vienna DC ";
            return prompt.TryComplete();
        };
        _simulation.CyberArk.Accounts.Add(new CyberArkAccount("12_8", "service", "corp.local", "svc-mail", "Services", "WIN-DOM-Services") { Computers = ["mail01"], IsLimitedToComputers = true });
        SignIn();
        Assert.Equal(VaultAccount with { Network = "Vienna DC" }, _context.Settings.Current.Defaults.CyberArk);
        Assert.True(ViewModel.ServersUseCyberArk);

        Connect(own);
        Assert.Equal(new InfrastructureAccessTarget("app01.corp.local", "12_9", "adm-berg", "corp.local", "Vienna DC"), Assert.Single(_simulation.CyberArk.Targets));
        Assert.Null(ViewModel.CyberArkNode); // CyberArk adds nothing to the tree
        Assert.Contains("adm-berg@corp.local (CyberArk)", ViewModel.RootNodes.OfType<FolderNodeViewModel>().Single().Children[0].ToolTip, StringComparison.Ordinal);

        // A typed host goes the same way; an exception doesn't.
        ViewModel.SearchText = "new07.corp.local";
        Assert.Equal([("new07.corp.local", "CyberArk"), ("new07.corp.local", "Direct")], ViewModel.SearchResults.Select(r => (r.Title, r.Meta)));
        ViewModel.OpenSearchResultCommand.Execute(ViewModel.SearchResults.Single(r => r is { Host: not null, Directly: false }));
        Settle();
        Assert.Equal("new07.corp.local", _simulation.CyberArk.Targets[^1].Computer);

        _context.Dialogs.OnPromptCredentials = _ => false;
        Connect(AddToLibrary(CyberArkAccess.NotUsed, host: "lab01"));
        ViewModel.SearchText = "new08.corp.local";
        ViewModel.OpenSearchResultCommand.Execute(ViewModel.SearchResults.Single(r => r.Directly));
        Settle();
        Assert.Equal(2, _simulation.CyberArk.Targets.Count);
        Assert.Equal(2, _context.Dialogs.CredentialPrompts.Count);

        // Decided: not asked again.
        ViewModel.SignOutOfCyberArkCommand.Execute(null);
        SignIn();
        Assert.Single(_context.Dialogs.AccountPrompts);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConnectingDirectly_IsRemembered_ClosingTheQuestionIsNot(bool answered)
    {
        AddToLibrary(access: null);
        _context.Dialogs.OnChooseAccount = prompt =>
        {
            if (answered)
            {
                prompt.ConnectDirectly();
            }

            return answered;
        };
        SignIn();
        Assert.Equal(answered ? CyberArkAccess.NotUsed : null, _context.Settings.Current.Defaults.CyberArk);
        Assert.False(ViewModel.ServersUseCyberArk);

        ViewModel.SignOutOfCyberArkCommand.Execute(null);
        SignIn();
        Assert.Equal(answered ? 1 : 2, _context.Dialogs.AccountPrompts.Count);
    }

    [AvaloniaFact]
    public void TheSettings_ChangeTheAccountOfAllServers()
    {
        SignIn();
        Save(_ => { });
        Assert.Null(_context.Settings.Current.Defaults.CyberArk); // untouched stays undecided

        Save(d => d.CyberArkChoice = d.CyberArkChoices.Single(c => c.Text.StartsWith("adm-berg", StringComparison.Ordinal)));
        Assert.Equal(VaultAccount, _context.Settings.Current.Defaults.CyberArk);

        Save(d => d.CyberArkChoice = d.CyberArkChoices[0]);
        Assert.Equal(CyberArkAccess.NotUsed, _context.Settings.Current.Defaults.CyberArk);

        void Save(Action<SettingsOverridesViewModel> change)
        {
            _context.Dialogs.OnSettings = settings =>
            {
                Assert.True(settings.ShowsCyberArkForServers);
                change(settings.Defaults);
                return true;
            };
            ViewModel.OpenSettingsCommand.Execute(null);
            Settle();
        }
    }

    [AvaloniaFact]
    public void TheSwitch_ConnectsDirectly_AndRemembersTheAccount()
    {
        var own = AddToLibrary(access: null);
        _simulation.CyberArk.Accounts.Add(new CyberArkAccount("12_7", "x", "corp.local", "adm-zeta", "Admins", "WinDomain"));
        _context.Dialogs.OnPromptCredentials = _ => false;
        ViewModel.ToggleServersCyberArkCommand.Execute(null); // nothing decided yet: signs in and asks
        Settle();
        Assert.False(ViewModel.ServersUseCyberArk); // the question was closed

        _context.Dialogs.OnChooseAccount = prompt =>
        {
            prompt.Network = "Vienna DC";
            return prompt.TryComplete();
        };
        ViewModel.ToggleServersCyberArkCommand.Execute(null);
        Settle();
        Assert.True(ViewModel.ServersUseCyberArk);

        ViewModel.UseAccountForServersCommand.Execute(ViewModel.ServersAccounts.Single(a => a.Text.StartsWith("adm-zeta", StringComparison.Ordinal)));
        Assert.Equal("adm-zeta@corp.local  ·  Admins", ViewModel.ServersAccounts.Single(a => a.IsSelected).Text);
        Connect(own);
        Assert.Equal(("12_7", "Vienna DC"), (_simulation.CyberArk.Targets[^1].AccountId, _simulation.CyberArk.Targets[^1].Network));
        ViewModel.CloseSessionCommand.Execute(Session);

        ViewModel.ToggleServersCyberArkCommand.Execute(null);
        Connect(own);
        Assert.Single(_simulation.CyberArk.Targets);
        Assert.Single(_context.Dialogs.CredentialPrompts);

        ViewModel.SignOutOfCyberArkCommand.Execute(null); // the switch works signed out, too
        ViewModel.ToggleServersCyberArkCommand.Execute(null);
        Settle();
        Assert.Equal(2, _context.Dialogs.AccountPrompts.Count);
        Assert.Equal("adm-zeta@corp.local", ViewModel.ServersAccounts.Single(a => a.IsSelected).Text);
        Assert.Equal("Vienna DC", _context.Settings.Current.Defaults.CyberArk!.Network);
    }
    [AvaloniaFact]
    public void AServer_OffersItsOwnAccounts_AndRemembersTheWay()
    {
        _context.Settings.Update(s => s with { Defaults = s.Defaults with { CyberArk = VaultAccount with { Network = "Vienna DC" } } });
        _simulation.CyberArk.Accounts.Add(new CyberArkAccount("12_8", "service", "corp.local", "svc-mail", "Services", "WIN-DOM-Services") { Computers = ["mail01"], IsLimitedToComputers = true });
        SignIn();
        var mail = AddToLibrary(access: null, host: "mail01.corp.local");
        var app = AddToLibrary(access: null);
        Assert.Equal(["Default (adm-berg@corp.local)", "Temporary account", "Direct connection"], Node(app).Ways.Select(w => w.Text));
        Assert.Equal(["Default (adm-berg@corp.local)", "svc-mail@corp.local  ·  Services", "Temporary account", "Direct connection"], Node(mail).Ways.Select(w => w.Text));
        Assert.Equal(string.Empty, Node(mail).Detail);

        ConnectAs(mail, "svc-mail");
        Assert.Equal(new InfrastructureAccessTarget("mail01.corp.local", "12_8", "svc-mail", "corp.local", "Vienna DC"), Assert.Single(_simulation.CyberArk.Targets));
        Assert.Equal("svc-mail@corp.local", Node(mail).Detail);
        Assert.StartsWith("svc-mail", Node(mail).Ways.Single(w => w.IsSelected).Text, StringComparison.Ordinal);

        // Open: asks before it connects again, in the same tab.
        _context.Dialogs.OnPromptCredentials = prompt =>
        {
            prompt.UserName = "local";
            prompt.Password = "x";
            return true;
        };
        _context.Dialogs.ConfirmResult = false;
        ConnectAs(mail, "Direct");
        Assert.Empty(_context.Dialogs.CredentialPrompts);
        Assert.Equal("svc-mail@corp.local", Node(mail).Detail);

        _context.Dialogs.ConfirmResult = true;
        ConnectAs(mail, "Direct");
        Assert.Single(_context.Dialogs.CredentialPrompts);
        Assert.Equal("local", Session.UserText);
        Assert.False(Session.Security!.IsThroughCyberArk);
        Assert.Equal("directly", Node(mail).Detail);

        ConnectAs(mail, "Default");
        Assert.Null(_context.Library.Current.Connections.Single(e => e.Id == mail.Id).Overrides.CyberArk);
        Assert.Equal("12_9", _simulation.CyberArk.Targets[^1].AccountId);
        Assert.True(Session.Security!.IsThroughCyberArk);
    }

    [AvaloniaFact]
    public void ALostSession_ComesBackWithItsAccount_WhateverWasSwitchedMeanwhile()
    {
        _context.Settings.Update(s => s with { Defaults = s.Defaults with { CyberArk = VaultAccount } });
        SignIn();
        Connect(AddToLibrary(access: null));
        _simulation.Engine.SignIn();
        Settle();
        ViewModel.ToggleServersCyberArkCommand.Execute(null);

        _simulation.Engine.LoseConnection();
        Settle();
        Assert.Equal(2, _simulation.CyberArk.Targets.Count);
        Assert.Equal("12_9", _simulation.CyberArk.Targets[^1].AccountId);
    }
    [AvaloniaFact]
    public void EveryButtonOfThePanel_Works()
    {
        AddToLibrary(access: null);
        _simulation.CyberArk.Accounts.Add(new CyberArkAccount("12_7", "x", "corp.local", "adm-zeta", "Admins", "WinDomain"));
        _context.Dialogs.OnChooseAccount = prompt => prompt.TryComplete();
        var window = new MainWindow { DataContext = ViewModel, Width = 1280, Height = 800 };
        window.Show();
        Open();
        Snapshots.Save(window, "cyberark-panel-signed-out");
        Click(window.CyberArkSignIn);
        Assert.True(ViewModel.IsCyberArkSignedIn);
        Assert.True(ViewModel.ServersUseCyberArk);
        Assert.False(window.CyberArkButton.Flyout!.IsOpen);

        Open();
        Snapshots.Save(window, "cyberark-panel");
        var chosen = window.CyberArkAccounts.GetVisualDescendants().OfType<RadioButton>().Single(r => r.IsChecked == true).GetVisualDescendants().OfType<Border>().First();
        Assert.Equal(window.FindResource(window.ActualThemeVariant, "SelectedBrush"), chosen.Background); // grey like every selected row
        Click(window.CyberArkAccounts.GetVisualDescendants().OfType<RadioButton>().Single(r => r.DataContext is CyberArkOption o && o.Text.StartsWith("adm-zeta", StringComparison.Ordinal)));
        Assert.Equal("12_7", _context.Settings.Current.Defaults.CyberArk!.AccountId);
        Assert.Equal("adm-zeta@corp.local  ·  Admins", ((CyberArkOption)window.CyberArkAccounts.GetVisualDescendants().OfType<RadioButton>().Single(r => r.IsChecked == true).DataContext!).Text);

        Click(window.CyberArkSwitch);
        Assert.False(ViewModel.ServersUseCyberArk);
        Assert.False(window.CyberArkSwitch.IsChecked);
        Click(window.CyberArkSwitch);
        Assert.True(ViewModel.ServersUseCyberArk);
        Assert.True(window.CyberArkSwitch.IsChecked);
        Click(window.CyberArkRefresh);
        Assert.True(ViewModel.IsCyberArkReady);

        window.CyberArkButton.Flyout!.Hide();
        ViewModel.SearchText = "a-rather-long-server-name-04.branch.corp.local";
        window.UpdateLayout();
        Snapshots.Save(window, "search-typed-host");
        ViewModel.SearchText = string.Empty;
        Open();

        ViewModel.ToggleLibraryCommand.Execute(null);
        window.UpdateLayout();
        Assert.True(window.SearchButton.TranslatePoint(default, window)!.Value.X < window.PanelButton.TranslatePoint(default, window)!.Value.X);
        Snapshots.Save(window, "panel-closed");
        ViewModel.ToggleLibraryCommand.Execute(null);
        window.UpdateLayout();
        var field = new Rect(window.SearchBox.TranslatePoint(default, window)!.Value, window.SearchBox.Bounds.Size);
        var toggle = new Rect(window.PanelButton.TranslatePoint(default, window)!.Value, window.PanelButton.Bounds.Size);
        Assert.True(field.Contains(toggle)); // the button is part of the field, at its end
        Assert.Equal(window.PanelCard.Bounds.Width, field.Width);
        Assert.Equal(8, field.Right - toggle.Right);
        Click(window.CyberArkSignOut);
        Assert.False(ViewModel.IsCyberArkSignedIn);
        Assert.Equal(1, _simulation.CyberArk.SignOuts);
        window.Close();

        void Open()
        {
            if (!window.CyberArkButton.Flyout!.IsOpen)
            {
                Click(window.CyberArkButton);
            }

            Assert.True(window.CyberArkButton.Flyout.IsOpen);
        }

        void Click(Control control)
        {
            Settle();
            var root = TopLevel.GetTopLevel(control)!;
            var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root)!.Value;
            root.MouseDown(at, MouseButton.Left);
            root.MouseUp(at, MouseButton.Left);
            Settle();
        }
    }

    [AvaloniaFact]
    public void TheMenuOfAServer_ShowsTheWays()
    {
        _context.Settings.Update(s => s with { Defaults = s.Defaults with { CyberArk = VaultAccount } });
        SignIn();
        var entry = AddToLibrary(CyberArkAccess.NotUsed);
        ViewModel.RootNodes.OfType<FolderNodeViewModel>().Single().IsExpanded = true;
        var window = new MainWindow { DataContext = ViewModel, Width = 1280, Height = 800 };
        window.Show();
        Settle();
        var row = window.Tree.GetVisualDescendants().OfType<Grid>().Single(g => g.ContextMenu is not null && g.DataContext is ConnectionNodeViewModel);
        row.ContextMenu!.Open(row);
        Settle();
        var menu = row.ContextMenu.Items.OfType<MenuItem>().Single(m => m.Header is "Connect as");
        menu.IsSubMenuOpen = true;
        Settle();
        var ways = menu.GetRealizedContainers().OfType<MenuItem>().ToList();
        Assert.Equal(["Default (adm-berg@corp.local)", "Temporary account", "Direct connection"], ways.Select(w => w.Header));
        Assert.Equal([false, false, true], ways.Select(w => w.IsChecked));
        Snapshots.Save(window, "cyberark-connect-as");

        ways[0].Command!.Execute(ways[0].CommandParameter);
        Settle();
        Assert.Equal("12_9", Assert.Single(_simulation.CyberArk.Targets).AccountId);
        Assert.Null(_context.Library.Current.Connections.Single(e => e.Id == entry.Id).Overrides.CyberArk);
        window.Close();
    }

    [AvaloniaFact]
    public void TheQuestion_Renders()
    {
        AddToLibrary(access: null);
        _context.Dialogs.OnChooseAccount = prompt =>
        {
            Picture(new CyberArkAccountWindow { DataContext = prompt }, "cyberark-servers");
            return false;
        };
        SignIn();
        Assert.Single(_context.Dialogs.AccountPrompts);
    }
    [AvaloniaFact]
    public void AConnectionOfTheLibrary_SignsInFirst_AndConnectsWithItsAccount()
    {
        Connect(AddToLibrary(VaultAccount with { Network = "Vienna DC" }));

        Assert.Single(_context.Dialogs.CyberArkSignIns);
        Assert.Equal(new InfrastructureAccessTarget("app01.corp.local", "12_9", "adm-berg", "corp.local", "Vienna DC"), Assert.Single(_simulation.CyberArk.Targets));
        Assert.Equal("gw-token1", _simulation.Engine.Connection!.GatewayToken);
    }

    [AvaloniaTheory]
    [InlineData("srv1.corp", null)]
    [InlineData("SRV1", null)]
    [InlineData("srv7.corp", "srv1.corp")]
    public void TheDomainIsSent_UnlessTheAccountIsTheComputersOwn(string host, string? domain)
    {
        Connect(AddToLibrary(CyberArkChoice.AccessWith(_simulation.CyberArk.Accounts[0]), host: host));
        Assert.Equal(domain, Assert.Single(_simulation.CyberArk.Targets).Domain);
    }

    [AvaloniaFact]
    public void AFolder_DecidesForItsConnections_UnlessOneSaysOtherwise()
    {
        SignIn();
        Connect(AddToLibrary(access: null, folderAccess: VaultAccount));
        Assert.Equal("12_9", Assert.Single(_simulation.CyberArk.Targets).AccountId);

        _context.Dialogs.OnPromptCredentials = _ => false;
        Connect(AddToLibrary(CyberArkAccess.NotUsed, folderAccess: VaultAccount, host: "lab01"));
        Assert.Single(_simulation.CyberArk.Targets);
        Assert.Single(_context.Dialogs.CredentialPrompts);
    }

    [AvaloniaTheory]
    [InlineData(false, CyberArkRoute.InfrastructureAccess)]
    [InlineData(true, CyberArkRoute.SessionManager)]
    public void SwitchedOff_OrWithPsm_ALibraryConnectionIsAnOrdinaryOne(bool enabled, CyberArkRoute route)
    {
        _context.Settings.Update(s => s with { CyberArk = s.CyberArk with { Enabled = enabled, Route = route } });
        _context.Dialogs.OnPromptCredentials = _ => false;
        Connect(AddToLibrary(VaultAccount));

        Assert.Single(_context.Dialogs.CredentialPrompts);
        Assert.Empty(_simulation.CyberArk.Targets);
    }

    [AvaloniaFact]
    public void ConnectingAFolder_AsksForOneSignIn()
    {
        AddToLibrary(access: null);
        var folder = _context.Library.Current.Folders[0];
        _context.Library.Update(l => l with
        {
            Folders = [folder with { Overrides = new ConnectionSettings { CyberArk = VaultAccount } }],
            Connections = [.. l.Connections, l.Connections[0] with { Id = Guid.NewGuid(), Name = "app02", Host = "app02.corp.local" }],
        });
        Settle();
        ViewModel.ConnectFolderCommand.Execute(ViewModel.RootNodes.OfType<FolderNodeViewModel>().Single());
        Settle();

        Assert.Equal(2, ViewModel.Sessions.Count);
        Assert.Single(_context.Dialogs.CyberArkSignIns);
    }

    [AvaloniaFact]
    public void ALostSession_ComesBackWithAFreshToken_AndWithoutAQuestion()
    {
        Connect(AddToLibrary(VaultAccount));
        _simulation.Engine.SignIn();
        Settle();
        _simulation.Engine.LoseConnection();
        Settle();

        Assert.Equal("gw-token2", _simulation.Engine.Connection!.GatewayToken);
        _simulation.Engine.SignIn();
        Settle();
        Assert.True(Session.IsConnected);
        Assert.Single(_context.Dialogs.CyberArkSignIns);
    }

    [AvaloniaFact]
    public void WhileCyberArkIsAway_ALostSessionWaits()
    {
        Connect(AddToLibrary(VaultAccount));
        _simulation.Engine.SignIn();
        Settle();
        _simulation.CyberArk.NextConnectFailure = new CyberArkException(CyberArkProblem.Unreachable, "CyberArk can't be reached.");
        _simulation.Engine.LoseConnection();
        Settle();

        Assert.Equal(3, _simulation.CyberArk.Targets.Count); // first, not reached, reached
        _simulation.Engine.SignIn();
        Settle();
        Assert.True(Session.IsConnected);
    }

    [AvaloniaFact]
    public void CyberArksRefusal_IsShown_WithItsCode()
    {
        SignIn();
        _simulation.CyberArk.NextConnectFailure = new CyberArkException(CyberArkProblem.NotEntitled, "No access to this computer.", "DPA_AUTHORIZATION");
        Connect(AddToLibrary(VaultAccount));

        Assert.True(Session.IsFailed);
        Assert.Equal("No access to this computer. (DPA_AUTHORIZATION)", Session.ErrorText);
        Assert.Empty(_simulation.Hosts);
    }

    [AvaloniaFact]
    public void AGatewayThatRefuses_IsExplained()
    {
        Connect(AddToLibrary(VaultAccount));
        _simulation.Engine.Drop(50331676, 0, "Remote Desktop can't connect for one of these reasons:\n\n1) ...");
        Settle();

        Assert.True(Session.IsFailed);
        Assert.StartsWith("Refused by CyberArk gateway", Session.ErrorText, StringComparison.Ordinal);
        Assert.Contains("50331676", Session.EndedDetail, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void AComputerThatWantsAPassword_IsExplained_AndNothingIsAsked()
    {
        Connect(AddToLibrary(VaultAccount));
        _simulation.Engine.Drop(7943);
        Settle();
        Assert.Contains("Password required", Session.ErrorText, StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnverifiedComputer_EndsTheAttempt_AlsoWhileRestoring(bool restoring)
    {
        Connect(AddToLibrary(VaultAccount));
        if (restoring)
        {
            _simulation.Engine.SignIn();
            Settle();
            _simulation.Engine.LoseConnection();
            Settle();
        }

        var attempts = _simulation.CyberArk.Targets.Count;
        _simulation.Engine.RefuseIdentity();
        Settle();
        Assert.True(Session.IsFailed);
        Assert.Equal("Windows could not verify the identity.", Session.ErrorText);
        Assert.Equal(attempts, _simulation.CyberArk.Targets.Count); // no more attempts
    }

    [AvaloniaFact]
    public async Task AFileFromThePortal_ConnectsWithoutASignIn_AndSignsInWhenItsTokenIsNoGood()
    {
        _context.Settings.Update(s => s with { CyberArk = new CyberArkSettings() });
        var target = new InfrastructureAccessTarget("app01.corp.local", "12_9", "adm-berg", "corp.local", null);
        await ViewModel.OpenRdpFileAsync(WriteFile(FakeCyberArk.PortalFile(target, "downloaded")));
        Settle();

        Assert.Contains("app01.corp.local", _context.Dialogs.Questions.Single(), StringComparison.Ordinal);
        Assert.Empty(_context.Dialogs.CyberArkSignIns);
        Assert.Equal("gw-downloaded", _simulation.Engine.Connection!.GatewayToken);
        Assert.Empty(_context.Library.Current.Connections);

        _simulation.Engine.Drop(2055, 0, "The logon attempt failed.");
        Settle();
        Assert.True(Session.IsFailed);

        ViewModel.ReconnectCommand.Execute(Session);
        Settle();
        Assert.Single(_context.Dialogs.CyberArkSignIns);
        Assert.Equal(target, Assert.Single(_simulation.CyberArk.Targets));
    }

    [AvaloniaFact]
    public async Task ImportingAFile_KeepsTheAccount_ButNotTheToken_AndSetsCyberArkUp()
    {
        _context.Settings.Update(s => s with { CyberArk = new CyberArkSettings() });
        var target = new InfrastructureAccessTarget("app01.corp.local", "12_9", "adm-berg", "corp.local", "Vienna DC");
        _context.Dialogs.OpenFilePaths = [WriteFile(FakeCyberArk.PortalFile(target, "downloaded"))];
        await ViewModel.ImportLibraryCommand.ExecuteAsync(null);
        Settle();

        var entry = Assert.Single(_context.Library.Current.Connections);
        Assert.Equal("app01.corp.local", entry.Host);
        Assert.Equal(VaultAccount with { Network = "Vienna DC" }, entry.Overrides.CyberArk);
        Assert.Null(entry.Overrides.GatewayHost);
        Assert.DoesNotContain("downloaded", System.Text.Json.JsonSerializer.Serialize(_context.Library.Current), StringComparison.Ordinal);
        Assert.Equal(("contoso", "anna.berg@company.example"), (_context.Settings.Current.CyberArk.Tenant, _context.Settings.Current.CyberArk.UserName));
        Assert.True(ViewModel.IsCyberArkEnabled);

        ViewModel.ConnectCommand.Execute(ViewModel.RootNodes.OfType<ConnectionNodeViewModel>().Single());
        Settle();
        Assert.Equal(target, Assert.Single(_simulation.CyberArk.Targets));
    }

    [AvaloniaFact]
    public async Task AFileWithAnotherGateway_IsNotTakenForCyberArks()
    {
        _context.Dialogs.ConfirmResult = false;
        var target = new InfrastructureAccessTarget("app01", null, null, null, null);
        await ViewModel.OpenRdpFileAsync(WriteFile(FakeCyberArk.PortalFile(target, "t", gateway: "contoso.rdp.cyberark.cloud.attacker.example")));
        Assert.DoesNotContain("Open CyberArk connection", _context.Dialogs.Messages);
        Assert.Empty(_simulation.Hosts);
    }

    [AvaloniaFact]
    public void ThePolicy_DecidesTheWay()
    {
        using var context = new TestContext(LibraryData.Empty, _simulation.Services);
        var vm = new MainViewModel(context.Library, context.Settings, context.Dialogs, context.Paths, _simulation.Services)
        {
            CyberArkPolicy = CyberArkPolicy.None with { Tenant = "contoso", Route = CyberArkRoute.SessionManager },
        };
        vm.SignInToCyberArkCommand.Execute(null);
        Settle();
        vm.ConnectCommand.Execute(vm.CyberArkNode!.Children.First(a => a.Name == "srv1.corp"));
        Settle();
        Assert.Single(_simulation.CyberArk.Connects);
        Assert.Empty(_simulation.CyberArk.Targets);
    }
    [Fact]
    public void TheEditor_OffersTheAccounts_AndKeepsWhatWasChosen()
    {
        var vm = new SettingsOverridesViewModel(ConnectionSettings.Empty, ConnectionSettings.SecureDefaults);
        Assert.False(vm.OffersCyberArk);
        vm.OfferCyberArk(_simulation.CyberArk.Accounts, isSignedIn: true);
        Assert.False(vm.UsesCyberArk);
        Assert.Null(vm.ToSettings().CyberArk);

        vm.CyberArkChoice = vm.CyberArkChoices.Single(c => c.Text.StartsWith("adm-berg@corp.local", StringComparison.Ordinal));
        vm.CyberArkNetwork = " Vienna DC ";
        Assert.True(vm.UsesCyberArk);
        Assert.Equal(VaultAccount with { Network = "Vienna DC" }, vm.ToSettings().CyberArk);

        vm.CyberArkNetwork = "x /a other";
        Assert.NotNull(vm.Validate());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheEditor_NeverLosesASavedAccount(bool offered)
    {
        var saved = new ConnectionSettings { CyberArk = VaultAccount with { Network = "Vienna DC" } };
        var vm = new SettingsOverridesViewModel(saved, ConnectionSettings.SecureDefaults);
        if (offered)
        {
            vm.OfferCyberArk([], isSignedIn: false); // signed out: the account isn't in the list
            Assert.Equal("adm-berg@corp.local", vm.CyberArkChoice!.Text);
        }

        Assert.Equal(saved, vm.ToSettings());
    }

    [AvaloniaFact]
    public void EditingAConnectionOrAFolder_ShowsTheAccounts()
    {
        SignIn();
        var entry = AddToLibrary(VaultAccount with { Network = "Vienna DC" });
        _context.Dialogs.OnEditConnection = editor =>
        {
            editor.SelectedSection = 1;
            Assert.Equal("adm-berg@corp.local  ·  Admins", editor.Overrides.CyberArkChoice!.Text);
            Picture(new ConnectionEditorWindow { DataContext = editor }, "cyberark-connection");
            return editor.TryComplete();
        };
        ViewModel.EditCommand.Execute(ViewModel.RootNodes.OfType<FolderNodeViewModel>().Single().Children[0]);
        Assert.Equal(entry.Overrides, _context.Library.Current.Connections.Single().Overrides);

        _context.Dialogs.OnEditFolder = editor =>
        {
            editor.SelectedSection = 5;
            Assert.StartsWith("Inherit", editor.Overrides.CyberArkChoice!.Text, StringComparison.Ordinal);
            Picture(new FolderEditorWindow { DataContext = editor }, "cyberark-folder");
            editor.Overrides.CyberArkChoice = editor.Overrides.CyberArkChoices[2];
            return editor.TryComplete();
        };
        ViewModel.EditCommand.Execute(ViewModel.RootNodes.OfType<FolderNodeViewModel>().Single());
        Assert.Equal(new CyberArkAccess(), _context.Library.Current.Folders.Single().Overrides.CyberArk);

        _context.Dialogs.OnSettings = settings =>
        {
            for (var section = 0; section < 6; section++)
            {
                settings.SelectedSection = section;
                Picture(new SettingsWindow { DataContext = settings }, $"settings-{section}");
            }

            return false;
        };
        ViewModel.OpenSettingsCommand.Execute(null);

    }

    private static void Picture(Window window, string name)
    {
        window.Show();
        Snapshots.Save(window, name);
        window.Close();
    }
    [AvaloniaFact]
    public void TheMarkIsGrey_AndItsLightTellsTheState()
    {
        var window = new MainWindow { DataContext = ViewModel, Width = 1280, Height = 800 };
        window.Show();
        Settle();
        Assert.DoesNotContain("connected", Light(window.CyberArkButton).Classes);

        SignIn();
        window.UpdateLayout();
        var light = Light(window.CyberArkButton);
        Assert.Contains("connected", light.Classes);
        Assert.DoesNotContain("connecting", light.Classes);
        window.Close();

        static Border Light(Control button) => button.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("led"));
    }
}
