using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using RDPManager.Simulator;
using Xunit;

namespace RDPManager.Rdp.Tests;

public sealed class ServerCertificateProbeTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static Task<ServerIdentityResult> Check(FakeRdpServer server, string name = "localhost", TimeSpan? timeout = null) =>
        ServerCertificateProbe.CheckAsync("127.0.0.1", server.Port, name, timeout ?? Timeout);

    [Fact]
    public async Task SelfSignedNlaServer_IsNotVerified_ButNlaCanBeRequired()
    {
        await using var server = new FakeRdpServer(ServerBehavior.Nla);
        var result = await Check(server);

        Assert.Null(result.NotChecked);
        Assert.False(result.IsVerified);
        Assert.Contains(result.Problems, p => p.Contains("Untrusted issuer", StringComparison.Ordinal));
        Assert.Equal(64, result.Thumbprint!.Length);
        Assert.True(result.CanRequireNla);
    }

    [Theory]
    [InlineData(ServerBehavior.TlsOnly)]
    [InlineData(ServerBehavior.NlaWithoutDirectTls)]
    [InlineData(ServerBehavior.SwitchAndDowngrade)] // the second connection shows another certificate
    public async Task NlaIsNotRequired_WhenTheServerCouldNotHandleItOrIsInconsistent(ServerBehavior behavior)
    {
        await using var server = new FakeRdpServer(behavior);
        var result = await Check(server);

        Assert.NotNull(result.Certificate);
        Assert.False(result.CanRequireNla);
    }

    [Fact]
    public async Task WrongName_IsReportedWithBothNames()
    {
        await using var server = new FakeRdpServer(ServerBehavior.Nla, TestCertificates.Create("other.example"));
        var result = await Check(server, "wanted.example");

        Assert.Contains(result.Problems, p => p.Contains("other.example", StringComparison.Ordinal) && p.Contains("wanted.example", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExpiredCertificate_IsReported()
    {
        await using var server = new FakeRdpServer(ServerBehavior.Nla, TestCertificates.Create("localhost", expired: true));
        var result = await Check(server);

        Assert.Contains(result.Problems, p => p.Contains("Expired", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ServerBehavior.LegacyOnly)]
    [InlineData(ServerBehavior.RefuseNegotiation)]
    [InlineData(ServerBehavior.CloseImmediately)]
    [InlineData(ServerBehavior.Garbage)]
    [InlineData(ServerBehavior.Truncated)]
    [InlineData(ServerBehavior.OversizedLength)]
    public async Task BrokenOrOldServers_AreNotChecked_WithAReason_AndNeverTrusted(ServerBehavior behavior)
    {
        await using var server = new FakeRdpServer(behavior);
        var result = await Check(server);

        Assert.Null(result.Certificate);
        Assert.False(result.IsVerified);
        Assert.False(result.CanRequireNla);
        Assert.False(string.IsNullOrWhiteSpace(result.NotChecked));
        Assert.True(result.Answered);
    }

    [Theory]
    [InlineData(ServerBehavior.Silent)]
    [InlineData(ServerBehavior.StalledTls)]
    public async Task HangingServers_EndAtTheTimeout(ServerBehavior behavior)
    {
        await using var server = new FakeRdpServer(behavior);
        var watch = Stopwatch.StartNew();
        var result = await Check(server, timeout: TimeSpan.FromMilliseconds(500));

        Assert.Equal("timeout", result.NotChecked);
        Assert.InRange(watch.Elapsed, TimeSpan.FromMilliseconds(400), TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task ClosedPort_IsNotChecked()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var result = await ServerCertificateProbe.CheckAsync("127.0.0.1", port, "localhost", Timeout);
        Assert.NotNull(result.NotChecked);
        Assert.False(result.Answered);
    }

    [Fact]
    public async Task NothingIsSentAfterTheHandshake()
    {
        await using var server = new FakeRdpServer(ServerBehavior.Nla);
        await Check(server);
        SpinWait.SpinUntil(() => server.Visits.Count == 2, TimeSpan.FromSeconds(5));

        Assert.Equal(2, server.Visits.Count);
        Assert.All(server.Visits, v => Assert.Equal("nothing", v.FirstData));
    }
}
