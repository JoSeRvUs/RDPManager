using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using RDPManager.Core.Connections;
using RDPManager.Core.Providers;
using RDPManager.Rdp;
using RDPManager.Simulator;

// RDPManager.GatewayCheck [host[:port] user]     the password comes from E2E_PASSWORD
// Without a host: the token arrives at the gateway, and a wrong one is refused without any prompt.
// With one: the same, and then a whole session through the gateway.
internal static class Program
{
    private const string Token = "secureaccess";

    private static readonly List<(bool Passed, string Text)> Results = [];

    [STAThread]
    private static int Main(string[] args)
    {
        AcceptTestCertificates();
        AppBuilder.Configure<Application>().UsePlatformDetect().StartWithClassicDesktopLifetime([], lifetime =>
        {
            lifetime.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            lifetime.Startup += async (_, _) =>
            {
                try
                {
                    Application.Current!.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
                    await RunAsync(args);
                }
                catch (Exception ex)
                {
                    Results.Add((false, ex.ToString()));
                }

                lifetime.Shutdown();
            };
        });
        foreach (var (passed, text) in Results)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {text}");
        }

        return Results.All(r => r.Passed) ? 0 : 1;
    }

    private static async Task RunAsync(string[] args)
    {
        (string Host, int Port)? target = args.Length >= 2
            ? args[0].Split(':') is [var h, var p] ? (h, int.Parse(p, System.Globalization.CultureInfo.InvariantCulture)) : (args[0], 3389)
            : null;

        await using (var gateway = new FakeGateway(Token, relayTo: null, IPAddress.Parse("127.0.0.2")))
        {
            var outcome = await ConnectAsync(gateway, Token, "target.contoso.example", "tester", string.Empty);
            var visit = gateway.Visits.LastOrDefault(v => v.Target is not null);
            Check(visit?.Token == Token, $"the gateway received the token (got \"{visit?.Token}\"; {outcome}; {string.Join(" | ", gateway.Faults)})");
            Check(visit?.Target == "target.contoso.example:3389", $"and the computer to connect to (got {visit?.Target})");
        }

        await using (var gateway = new FakeGateway("another token", relayTo: null, IPAddress.Parse("127.0.0.2")))
        {
            var outcome = await ConnectAsync(gateway, Token, "target.contoso.example", "tester", string.Empty);
            Check(gateway.Visits.Any(v => v.Token == Token) && outcome.Disconnected, $"a refused token ends the attempt ({outcome})");
        }

        // As CyberArk connects people: no password anywhere, and a computer (its proxy) that wants TLS but not NLA. The
        // engine must go on without asking for credentials and send the start of the session.
        {
            var (outcome, visit) = await ConnectToFakeServerAsync(trust: true);
            Check(visit?.FirstData == "session setup without NLA", $"without a password the session starts behind the gateway (the server got {visit?.FirstData}; {outcome})");
        }

        // Only the engine sees the certificate of a computer behind a gateway: when it is no good, the attempt has to end
        // by itself, without a Windows dialog that stays.
        {
            var (outcome, visit) = await ConnectToFakeServerAsync(trust: false);
            Check(outcome.Text.Contains("could not verify", StringComparison.Ordinal) && visit?.FirstData == "nothing", $"a computer that can't be verified is refused ({outcome})");
        }

        if (target is { } to)
        {
            await using var gateway = new FakeGateway(Token, to, IPAddress.Parse("127.0.0.2"));
            var outcome = await ConnectAsync(gateway, Token, to.Host, args[1], Environment.GetEnvironmentVariable("E2E_PASSWORD") ?? string.Empty);
            Check(outcome.SignedIn, $"a session through the gateway signed in ({outcome}; {string.Join(" | ", gateway.Faults)})");
        }

        Check(RdpSessionHost.UnexpectedDialogCount == 0, $"no Windows dialog appeared ({RdpSessionHost.UnexpectedDialogCount})");
    }

    private static async Task<(Outcome Outcome, ServerVisit? Visit)> ConnectToFakeServerAsync(bool trust)
    {
        await using var server = new FakeRdpServer(ServerBehavior.TlsOnly);
        await using var gateway = new FakeGateway(Token, ("127.0.0.1", server.Port), IPAddress.Parse("127.0.0.2"));
        var outcome = await ConnectAsync(gateway, Token, "target.contoso.example", "secureaccess /i tester /a target", string.Empty, trust, seconds: 4);
        return (outcome, server.Visits.LastOrDefault());
    }

    private sealed record Outcome(bool SignedIn, bool Disconnected, string Text, double Seconds, string Network)
    {
        public override string ToString() => $"{Text}, {Seconds:0.0} s{Network}";
    }

    private static async Task<Outcome> ConnectAsync(FakeGateway gateway, string token, string server, string user, string password, bool trust = true, int seconds = 45)
    {
        using var host = new RdpSessionHost();
        var window = new Window { Width = 1024, Height = 700, Content = host.View, ShowActivated = false, Title = "Gateway check" };
        var done = new TaskCompletionSource<Outcome>();
        var watch = Stopwatch.StartNew();
        var network = string.Empty;
        host.Diagnostic += (_, text) => Console.WriteLine($"      {watch.Elapsed.TotalSeconds:0.0} {text}");
        host.NetworkChanged += (_, n) => network = $", network {n}";
        host.LoginCompleted += async (_, _) =>
        {
            var seconds = watch.Elapsed.TotalSeconds;
            await Task.Delay(6000); // the engine measures the line meanwhile
            done.TrySetResult(new Outcome(true, false, "signed in", seconds, network));
        };
        host.Disconnected += (_, e) => done.TrySetResult(new Outcome(false, true, $"disconnected {e.Reason}/{e.ExtendedReason} {e.Message}", watch.Elapsed.TotalSeconds, network));
        window.Show();
        using (var connection = new PreparedConnection
        {
            Server = server,
            UserName = user,
            GatewayToken = token,
            TrustServerIdentity = trust, // true: any certificate is good (a test computer's own)
            DesktopWidth = 1024,
            DesktopHeight = 700,
            Settings = ConnectionSettings.SecureDefaults with { GatewayHost = "127.0.0.2", GatewayPort = gateway.Port },
        })
        {
            connection.SetSecret(password);
            host.Connect(connection);
        }

        var finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(seconds)));
        var outcome = finished == done.Task ? await done.Task : new Outcome(false, false, $"no answer in {seconds} s", seconds, network);
        host.Disconnect();
        await Task.Delay(500);
        window.Close();
        return outcome;
    }

    private static void Check(bool passed, string text) => Results.Add((passed, text));

    /// <summary>
    /// The test gateway's certificate is made in memory and must not be installed on the machine. So this test process,
    /// and only it, treats every certificate as good: its own copy of Windows' check is replaced with "no errors".
    /// </summary>
    private static unsafe void AcceptTestCertificates()
    {
        byte[] noErrors = [0x41, 0xC7, 0x41, 0x04, 0, 0, 0, 0, 0xB8, 1, 0, 0, 0, 0xC3]; // status->dwError = 0; return TRUE
        var check = NativeLibrary.GetExport(NativeLibrary.Load("crypt32.dll"), "CertVerifyCertificateChainPolicy");
        const uint ExecuteReadWrite = 0x40;
        if (!VirtualProtect(check, (nuint)noErrors.Length, ExecuteReadWrite, out var before))
        {
            throw new InvalidOperationException("The certificate check of this process could not be replaced.");
        }

        Marshal.Copy(noErrors, 0, check, noErrors.Length);
        VirtualProtect(check, (nuint)noErrors.Length, before, out _);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool VirtualProtect(nint address, nuint size, uint protection, out uint before);
}
