using RDPManager.Integrations.CyberArk;
using RDPManager.Rdp;

namespace RDPManager.Desktop.ViewModels;

/// <summary>What a session needs from the network and the engine; tests plug in simulations.</summary>
public sealed record SessionServices
{
    public Func<IRdpSessionHost> CreateHost { get; init; } = static () => new RdpSessionHost();

    /// <summary>(host, last known address) to the address to connect to.</summary>
    public Func<string, string?, Task<HostResolution>> ResolveHost { get; init; } = HostResolver.ResolveAsync;

    /// <summary>(address, port, host name, timeout) to what the server's certificate check found.</summary>
    public Func<string, int, string, TimeSpan, Task<ServerIdentityResult>> CheckIdentity { get; init; } = ServerCertificateProbe.CheckAsync;

    /// <summary>(address, port, timeout) to the time a TCP connection takes; null when nothing answers.</summary>
    public Func<string, int, TimeSpan, Task<TimeSpan?>> MeasurePort { get; init; } = HostResolver.MeasurePortAsync;

    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    public Func<CyberArkTenant, ICyberArkClient> CreateCyberArk { get; init; } = static tenant => new CyberArkClient(tenant);
}
