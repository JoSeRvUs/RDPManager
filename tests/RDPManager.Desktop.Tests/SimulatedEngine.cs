using Avalonia;
using Avalonia.Controls;
using RDPManager.Core.Providers;
using RDPManager.Core.Sessions;
using RDPManager.Desktop.ViewModels;
using RDPManager.Rdp;

namespace RDPManager.Desktop.Tests;

/// <summary>Stands in for the RDP engine: records what it is told and raises whatever event a test wants.</summary>
internal sealed class SimulatedHost : IRdpSessionHost
{
    public event EventHandler? Connected;

    public event EventHandler? LoginCompleted;

    public event EventHandler<SessionDisconnectedEventArgs>? Disconnected;

    public event EventHandler<string>? StatusChanged;

    public event EventHandler? FullScreenRequested;

    public event EventHandler? LeaveFullScreenRequested;

    public event EventHandler? EngineReady;

    public event EventHandler<PixelSize>? RemoteSizeChanged;

    public event EventHandler<NetworkQuality>? NetworkChanged;

    public event EventHandler<string>? Diagnostic;

    public Control View { get; } = new Border();

    public nint WindowHandle { get; set; }

    public PreparedConnection? Connection { get; private set; }

    public string? Secret { get; private set; }

    public bool IsDisposed { get; private set; }

    public int DisconnectCalls { get; private set; }

    public int ConnectCalls { get; private set; }

    public void Connect(PreparedConnection connection)
    {
        ConnectCalls++;
        Connection = connection;
        Secret = new string(connection.Secret);
        EngineReady?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, "Connecting...");
        Diagnostic?.Invoke(this, "simulated engine");
    }

    /// <summary>The real engine reports its end some time after it was asked to disconnect.</summary>
    public bool DisconnectsLate { get; set; }

    public void Disconnect()
    {
        DisconnectCalls++;
        if (!DisconnectsLate)
        {
            FinishDisconnect();
        }
    }

    public void FinishDisconnect()
    {
        Disconnected?.Invoke(this, new SessionDisconnectedEventArgs(1, 0, "An internal error has occurred.", initiatedLocally: true));
    }

    public void Focus()
    {
    }

    public int CtrlAltDelCount { get; private set; }

    public bool SendCtrlAltDel()
    {
        CtrlAltDelCount++;
        return true;
    }

    public void Dispose() => IsDisposed = true;

    public void SignIn(int width = 1280, int height = 720)
    {
        Connected?.Invoke(this, EventArgs.Empty);
        LoginCompleted?.Invoke(this, EventArgs.Empty);
        RemoteSizeChanged?.Invoke(this, new PixelSize(width, height));
    }

    public void Drop(int reason, int? extended = 0, string? message = null) =>
        Disconnected?.Invoke(this, new SessionDisconnectedEventArgs(reason, extended, message, initiatedLocally: false));

    /// <summary>Behind a gateway: Windows could not verify the computer.</summary>
    public void RefuseIdentity() =>
        Disconnected?.Invoke(this, new SessionDisconnectedEventArgs(263, 0, "Windows could not verify the identity.", initiatedLocally: false, DisconnectCategory.NotVerified));

    public void Measure(int milliseconds, int kilobits) => NetworkChanged?.Invoke(this, new NetworkQuality(4, kilobits, milliseconds));

    public void Report(string status) => StatusChanged?.Invoke(this, status);

    /// <summary>The network fails under the session.</summary>
    public void LoseConnection() => Drop(2308, 7);

    public void RequestFullScreen() => FullScreenRequested?.Invoke(this, EventArgs.Empty);

    public void RequestLeaveFullScreen() => LeaveFullScreenRequested?.Invoke(this, EventArgs.Empty);
}

/// <summary>The network and engine around the app, fully under the control of a test.</summary>
internal sealed class Simulation
{
    public List<SimulatedHost> Hosts { get; } = [];

    public SimulatedHost Engine => Hosts[^1];

    public Func<string, string?, HostResolution> Resolve { get; set; } = (_, _) => new HostResolution("192.0.2.10", false);

    public Func<ServerIdentityResult> Identity { get; set; } = Trusted;

    public List<string> IdentityChecks { get; } = [];

    /// <summary>The pauses between attempts to restore a session; they take no time unless a test holds them.</summary>
    public List<TimeSpan> Delays { get; } = [];

    public TaskCompletionSource? HoldDelay { get; set; }

    public Exception? EngineFailure { get; set; }

    public FakeCyberArk CyberArk { get; } = new();

    /// <summary>How long a computer takes to answer; null: it doesn't.</summary>
    public TimeSpan? PortAnswer { get; set; } = TimeSpan.FromMilliseconds(3);

    public List<(string Address, int Port)> PortChecks { get; } = [];

    public SessionServices Services => new()
    {
        CreateHost = () =>
        {
            if (EngineFailure is not null)
            {
                throw EngineFailure;
            }

            var host = new SimulatedHost();
            Hosts.Add(host);
            return host;
        },
        Delay = (delay, cancellation) =>
        {
            Delays.Add(delay);
            return HoldDelay?.Task.WaitAsync(cancellation) ?? Task.CompletedTask;
        },
        ResolveHost = (host, last) => Task.FromResult(Resolve(host, last)),
        MeasurePort = (address, port, _) =>
        {
            PortChecks.Add((address, port));
            return Task.FromResult(PortAnswer);
        },
        CreateCyberArk = _ => CyberArk,
        CheckIdentity = (address, _, _, _) =>
        {
            IdentityChecks.Add(address);
            return Task.FromResult(Identity());
        },
    };

    public static ServerIdentityResult Trusted() => Certificate("trusted") with { IsVerified = true, Problems = [] };

    public static ServerIdentityResult SelfSigned(string seed = "self-signed") => Certificate(seed);

    public static ServerIdentityResult Unreachable() => new() { NotChecked = "unreachable" };

    private static ServerIdentityResult Certificate(string seed) => new()
    {
        Certificate = SharedCertificate.Value,
        Problems = ["The certificate is not from a trusted certifying authority."],
        Thumbprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(seed))),
        CanRequireNla = true,
    };

    private static readonly Lazy<System.Security.Cryptography.X509Certificates.X509Certificate2> SharedCertificate = new(() =>
    {
        using var key = System.Security.Cryptography.RSA.Create(2048);
        return new System.Security.Cryptography.X509Certificates.CertificateRequest(
                "CN=simulated", key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    });
}
