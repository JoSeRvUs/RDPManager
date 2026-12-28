using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using RDPManager.Core.Connections;
using RDPManager.Core.Sessions;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using RDPManager.Integrations.CyberArk;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>CyberArk: browser sign-in, the servers it offers, and the way through the company's PSM servers, through the real app.</summary>
public sealed class CyberArkSessionTests
{
    private static (TestContext Context, Simulation Simulation) Create()
    {
        var simulation = new Simulation();
        var context = new TestContext(LibraryData.Empty, simulation.Services);
        context.Settings.Update(s => s with { CyberArk = s.CyberArk with { Route = CyberArkRoute.SessionManager } });
        context.Dialogs.OnPromptCredentials = _ => throw new InvalidOperationException("A CyberArk connection must never ask for a password.");
        return (context, simulation);
    }

    private static void SignIn(TestContext context)
    {
        context.ViewModel.SignInToCyberArkCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
    }

    private static ConnectionNodeViewModel Account(TestContext context, string name) =>
        context.ViewModel.CyberArkNode!.Children.Single(a => a.Name == name);

    private static SessionViewModel Connect(TestContext context, string name = "srv1.corp")
    {
        context.ViewModel.ConnectCommand.Execute(Account(context, name));
        Dispatcher.UIThread.RunJobs();
        return context.ViewModel.Sessions.Single(s => s.Title == name);
    }

    [AvaloniaFact]
    public void Without_CyberArk_the_tree_has_no_CyberArk_row_and_offers_to_sign_in()
    {
        var (context, _) = Create();
        using var _ = context;

        Assert.Null(context.ViewModel.CyberArkNode);
        Assert.True(context.ViewModel.ShowEmptyLibrary);
    }

    [AvaloniaFact]
    public void The_switch_in_the_settings_shows_and_removes_everything_of_CyberArk()
    {
        var (context, simulation) = Create();
        using var _ = context;
        var window = new MainWindow { DataContext = context.ViewModel, Width = 1280, Height = 800 };
        window.Show();
        var mark = window.CyberArkButton;

        // A new user: no trace of it.
        Assert.False(context.ViewModel.IsCyberArkEnabled);
        Assert.False(mark.IsEffectivelyVisible);

        // Saving other settings doesn't decide it.
        Settings(use: null);
        Assert.Null(context.Settings.Current.CyberArk.Enabled);

        Settings(use: true);
        Assert.True(mark.IsEffectivelyVisible);
        Assert.False(context.ViewModel.IsCyberArkReady);
        Snapshots.Save(window, "cyberark-signed-out");

        SignIn(context);
        Assert.True(context.ViewModel.IsCyberArkReady);
        Assert.Equal("CyberArk: anna.berg@company.example", context.ViewModel.CyberArkToolTip);
        Snapshots.Save(window, "cyberark-signed-in");

        Settings(use: false);
        Assert.False(mark.IsEffectivelyVisible);
        Assert.Equal(1, simulation.CyberArk.SignOuts);
        Assert.Null(context.ViewModel.CyberArkNode);
        Assert.DoesNotContain(context.ViewModel.Rows, r => r is CyberArkNodeViewModel);

        Settings(use: true); // the tenant is still known
        Assert.NotNull(context.ViewModel.CyberArkNode);
        Assert.False(context.ViewModel.IsCyberArkSignedIn);
        window.Close();

        void Settings(bool? use)
        {
            context.Dialogs.OnSettings = s =>
            {
                s.UseCyberArk = use ?? s.UseCyberArk;
                return true;
            };
            context.ViewModel.OpenSettingsCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void With_a_tenant_it_is_on_until_the_user_switches_it_off()
    {
        var (context, _) = Create();
        using var _ = context;
        context.Settings.Update(s => s with { CyberArk = s.CyberArk with { Tenant = "contoso" } });
        Assert.True(context.ViewModel.IsCyberArkEnabled);

        context.Settings.Update(s => s with { CyberArk = s.CyberArk with { Enabled = false } });
        Assert.False(context.ViewModel.IsCyberArkEnabled);
        Assert.False(context.ViewModel.IsCyberArkConfigured);
    }

    [AvaloniaFact]
    public void Signing_in_lists_the_servers_with_their_user_and_remembers_only_names()
    {
        var (context, simulation) = Create();
        using var _ = context;

        SignIn(context);

        var node = context.ViewModel.CyberArkNode!;
        Assert.True(node.IsSignedIn);
        Assert.Equal([("dc1.corp", "tier0"), ("srv1.corp", "admin"), ("srv2.corp", "admin")], node.Children.Select(s => (s.Name, s.Detail)));
        Assert.Equal("3", node.CountText);
        Assert.False(context.ViewModel.ShowEmptyLibrary);
        Assert.Contains(context.ViewModel.Rows, r => r is CyberArkNodeViewModel);

        // The browser was opened with CyberArk's page; tenant and user name are remembered, nothing else.
        Assert.Single(context.Dialogs.OpenedLinks);
        Assert.Equal("contoso", context.Settings.Current.CyberArk.Tenant);
        Assert.Equal("anna.berg@company.example", context.Settings.Current.CyberArk.UserName);
        Assert.Equal(1, simulation.CyberArk.SignIns);

        // Ctrl+K finds CyberArk accounts too.
        context.ViewModel.SearchText = "dc1";
        Assert.Contains(context.ViewModel.SearchResults, i => i is { Title: "dc1.corp", Meta: "tier0" });
    }

    [AvaloniaFact]
    public void An_account_connects_through_PSM_with_a_one_time_ticket_and_no_password()
    {
        var (context, simulation) = Create();
        using var _ = context;
        SignIn(context);

        var session = Connect(context);
        simulation.Engine.SignIn();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(SessionState.Connected, session.State);
        var connection = simulation.Engine.Connection!;
        Assert.Equal("psm.corp", connection.Server);
        Assert.Equal("PSM@ticket1", connection.StartProgram);
        Assert.True(connection.SignInByTicket);
        Assert.False(connection.RequireNla);
        Assert.Equal(string.Empty, simulation.Engine.Secret);
        Assert.Equal(("12_1", "PSM-RDP", (string?)null), simulation.CyberArk.Connects.Single());
        Assert.Single(simulation.IdentityChecks); // the PSM server's identity was checked like any computer's
        Assert.True(session.Security!.IsThroughCyberArk);
        Assert.Empty(context.Dialogs.CredentialPrompts);
    }

    [AvaloniaFact]
    public void Connecting_while_signed_out_signs_in_first_and_then_connects()
    {
        var (context, simulation) = Create();
        using var _ = context;
        SignIn(context);
        simulation.CyberArk.Expire();
        Dispatcher.UIThread.RunJobs();
        Assert.False(context.ViewModel.CyberArkNode!.IsSignedIn);
        Assert.Equal("Sign in", context.ViewModel.CyberArkNode.CountText);

        Connect(context);

        Assert.Equal(2, context.Dialogs.CyberArkSignIns.Count);
        Assert.Contains("srv1.corp", context.Dialogs.CyberArkSignIns[1].Notice);
        Assert.Equal(SessionState.Connecting, context.ViewModel.Sessions.Single().State);
    }

    [AvaloniaFact]
    public void A_reason_is_asked_once_and_used_again_when_the_session_reconnects()
    {
        var (context, simulation) = Create();
        using var _ = context;
        simulation.CyberArk.ReasonRequired = true;
        context.Dialogs.TextAnswer = "Patch night INC-4711";
        SignIn(context);

        var session = Connect(context);
        simulation.Engine.SignIn();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(SessionState.Connected, session.State);
        Assert.Single(context.Dialogs.TextQuestions);

        // The network drops: a fresh ticket, the same reason, no questions.
        simulation.Engine.LoseConnection();
        Dispatcher.UIThread.RunJobs();

        Assert.Single(context.Dialogs.TextQuestions);
        Assert.Equal("Patch night INC-4711", simulation.CyberArk.Connects[^1].Reason);
        Assert.Equal("PSM@ticket3", simulation.Engine.Connection!.StartProgram);
    }

    [AvaloniaFact]
    public void Without_a_reason_nothing_connects()
    {
        var (context, simulation) = Create();
        using var _ = context;
        simulation.CyberArk.ReasonRequired = true;
        context.Dialogs.TextAnswer = null;
        SignIn(context);

        var session = Connect(context);

        Assert.Equal(SessionState.Failed, session.State);
        Assert.Contains("reason", session.ErrorText, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(simulation.Hosts);
    }

    [AvaloniaFact]
    public void A_refused_ticket_never_turns_into_a_password_prompt()
    {
        var (context, simulation) = Create();
        using var _ = context;
        SignIn(context);
        var session = Connect(context);

        simulation.Engine.Drop(2055, 0, "The logon attempt failed.");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(SessionState.Failed, session.State);
        Assert.Empty(context.Dialogs.CredentialPrompts);
        Assert.Contains("CyberArk", session.ErrorText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void An_unverified_PSM_server_is_asked_about_and_then_connected_with_a_fresh_ticket()
    {
        var (context, simulation) = Create();
        using var _ = context;
        simulation.Identity = () => Simulation.SelfSigned("psm");
        context.Dialogs.ServerIdentityResult = true;
        SignIn(context);

        Connect(context);

        Assert.Single(context.Dialogs.IdentityPrompts);
        Assert.Equal(2, simulation.CyberArk.Connects.Count); // the first ticket ran out while the user looked
        Assert.Equal("PSM@ticket2", simulation.Engine.Connection!.StartProgram);
    }

    [AvaloniaFact]
    public void CyberArk_errors_are_shown_with_their_code()
    {
        var (context, simulation) = Create();
        using var _ = context;
        SignIn(context);
        simulation.CyberArk.NextConnectFailure = new CyberArkException(CyberArkProblem.NotEntitled, "You are not authorized to use this account.", "PASWS013E");

        var session = Connect(context);

        Assert.Equal(SessionState.Failed, session.State);
        Assert.Equal("You are not authorized to use this account. (PASWS013E)", session.ErrorText);
    }

    [AvaloniaFact]
    public void CyberArk_accounts_are_not_library_items()
    {
        var (context, _) = Create();
        using var _ = context;
        SignIn(context);
        var account = Account(context, "srv1.corp");

        Assert.False(account.IsLocal);
        context.ViewModel.ToggleFavoriteCommand.Execute(account);
        context.ViewModel.DuplicateCommand.Execute(account);
        context.ViewModel.BeginRenameCommand.Execute(account);

        Assert.Empty(context.Library.Current.Connections);
        Assert.False(account.IsRenaming);
    }

    [AvaloniaFact]
    public void Signing_out_ends_the_sign_in_and_removes_the_accounts()
    {
        var (context, simulation) = Create();
        using var _ = context;
        SignIn(context);

        context.ViewModel.SignOutOfCyberArkCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, simulation.CyberArk.SignOuts);
        var node = context.ViewModel.CyberArkNode!;
        Assert.False(node.IsSignedIn);
        Assert.Empty(node.Children);
        Assert.Equal("Sign in", node.CountText);
    }

    [AvaloniaFact]
    public void The_tree_and_the_sign_in_dialog_render()
    {
        var (context, _) = Create();
        using var _ = context;
        SignIn(context);
        var window = new MainWindow { DataContext = context.ViewModel, Width = 1280, Height = 800 };
        window.Show();
        Snapshots.Save(window, "cyberark-tree");
        Assert.Contains(context.ViewModel.Rows, r => r.Name == "srv2.corp");
        window.Close();

        var dialog = new CyberArkSignInViewModel("contoso", "anna.berg@company.example", tenantSetByPolicy: false, null, _ => new FakeCyberArk(), _ => { });
        var signIn = new CyberArkSignInWindow { DataContext = dialog };
        signIn.Show();
        Snapshots.Save(signIn, "cyberark-signin");
        dialog.Stage = CyberArkSignInStage.Browser;
        Snapshots.Save(signIn, "cyberark-signin-browser");
        dialog.Stage = CyberArkSignInStage.Pin;
        Snapshots.Save(signIn, "cyberark-signin-pin");
        signIn.Close();
    }
}
