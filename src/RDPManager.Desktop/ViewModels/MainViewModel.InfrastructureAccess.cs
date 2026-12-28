using RDPManager.Core.Connections;
using RDPManager.Core.Providers;
using RDPManager.Integrations.CyberArk;
using Serilog;

namespace RDPManager.Desktop.ViewModels;

/// <summary>
/// Sessions through CyberArk's Secure Infrastructure Access (docs/CYBERARK.md §5): each connection gets a file with a
/// short-lived token and goes through CyberArk's gateway over HTTPS.
/// </summary>
public sealed partial class MainViewModel
{
    private const int MaxInfrastructureAccessAttempts = 3;

    /// <summary>Connection files the user opened, per session, so a tab can connect again without a sign-in. Only in memory.</summary>
    private readonly Dictionary<Guid, InfrastructureAccessConnection> _cyberArkFiles = [];

    private async Task<CyberArkStart> StartInfrastructureAccessAsync(SessionViewModel session, bool interactive, Func<bool> stillWanted)
    {
        var entry = session.Entry;
        var settings = Library.ResolveSettings(entry, AppDefaults);
        var access = !interactive && session.Security?.CyberArkAccess is { } same ? same : settings.CyberArk is { IsUsed: true } used ? used : new CyberArkAccess();
        var file = _cyberArkFiles.GetValueOrDefault(session.SessionId);
        if (file is not null && !IsSignedInAt(file))
        {
            Launch(file);
            return CyberArkStart.Started;
        }

        for (var attempt = 1; attempt <= MaxInfrastructureAccessAttempts; attempt++)
        {
            if (!IsCyberArkSignedIn && (!interactive || !await EnsureCyberArkSignInAsync($"Connection: {entry.Name}")))
            {
                return Fail("Not signed in to CyberArk");
            }

            if (!stillWanted())
            {
                return CyberArkStart.Failed;
            }

            if (interactive)
            {
                session.MarkPreparing("Requesting access...");
            }

            InfrastructureAccessConnection connection;
            try
            {
                var target = new InfrastructureAccessTarget(entry.Host, access.AccountId, access.UserName, access.DomainFor(entry.Host), access.Network);
                connection = await _cyberArk!.ConnectAsync(target, CancellationToken.None);
            }
            catch (CyberArkException ex) when (ex.Problem == CyberArkProblem.SignInRequired && interactive)
            {
                continue; // signs in again at the top
            }
            catch (CyberArkException ex)
            {
                Log.Warning("CyberArk: no access to {Host}: {Problem} {Code} {Correlation}", entry.Host, ex.Problem, ex.ErrorCode, ex.CorrelationId);
                if (ex.Problem == CyberArkProblem.Unreachable && !interactive)
                {
                    return CyberArkStart.Unreachable; // restoring: wait and try again
                }

                return Fail(ex.ErrorCode is null ? ex.Message : $"{ex.Message} ({ex.ErrorCode})");
            }

            if (!stillWanted())
            {
                return CyberArkStart.Failed;
            }

            Launch(connection);
            return CyberArkStart.Started;
        }

        return Fail("No connection from CyberArk");

        CyberArkStart Fail(string message)
        {
            if (Sessions.Contains(session) && session.State != Core.Sessions.SessionState.Closed)
            {
                session.MarkFailed(message);
            }

            return CyberArkStart.Failed;
        }

        void Launch(InfrastructureAccessConnection connection)
        {
            if (interactive)
            {
                session.MarkPreparing("Connecting via CyberArk...");
            }

            StartGatewayEngine(session, settings, access, connection);
        }
    }

    /// <summary>A fresh token is better than the one in a file, but only from the same company's CyberArk.</summary>
    private bool IsSignedInAt(InfrastructureAccessConnection file) =>
        IsCyberArkSignedIn && file.GatewayHost.StartsWith(_cyberArk!.Tenant.Subdomain + ".", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// With the app's own sharing settings. The engine itself refuses gateways and servers it can't verify, so nothing is
    /// asked.
    /// </summary>
    private void StartGatewayEngine(SessionViewModel session, ConnectionSettings settings, CyberArkAccess access, InfrastructureAccessConnection connection)
    {
        var area = SessionAreaPixels?.Invoke() ?? default;
        using var prepared = new PreparedConnection
        {
            Server = connection.Server,
            Port = connection.Port,
            UserName = connection.UserName,
            StartProgram = connection.StartProgram,
            GatewayToken = connection.GatewayToken,
            SignInByTicket = !connection.UsesCredSsp,
            DesktopWidth = area.Width,
            DesktopHeight = area.Height,
            Settings = settings with { GatewayHost = connection.GatewayHost, GatewayPort = connection.GatewayPort },
        };
        var security = new SessionSecurity
        {
            ThroughCyberArk = connection.GatewayHost,
            CyberArkRoute = CyberArkRoute.InfrastructureAccess,
            CyberArkAccess = access,
            Shared = SessionSecurity.SharedBy(settings),
        };
        session.UserText = access.DisplayNameOn(session.Entry.Host);
        LaunchEngine(session, prepared, security);
    }

    private static ConnectionEntry EntryFor(InfrastructureAccessConnection file) => new()
    {
        Id = Guid.NewGuid(),
        Name = file.Target.Computer,
        Host = file.Target.Computer,
        UserName = file.Target.Account,
        Overrides = new ConnectionSettings
        {
            CyberArk = new CyberArkAccess
            {
                AccountId = file.Target.AccountId,
                UserName = file.Target.Account,
                Domain = file.Target.Domain,
                Network = file.Target.Network,
            },
        },
    };

    /// <summary>A file from the portal names the tenant and the user: the first one sets CyberArk up.</summary>
    private void SetUpCyberArkFrom(InfrastructureAccessConnection file)
    {
        if (IsCyberArkConfigured)
        {
            return;
        }

        SaveSettings(s => s with
        {
            CyberArk = s.CyberArk with
            {
                Enabled = true,
                Tenant = string.IsNullOrWhiteSpace(s.CyberArk.Tenant) ? file.GatewayHost.Split('.')[0] : s.CyberArk.Tenant,
                UserName = string.IsNullOrWhiteSpace(s.CyberArk.UserName) ? file.Target.User : s.CyberArk.UserName,
            },
        });
        RaiseCyberArkState();
        RebuildLibrary();
    }
}
