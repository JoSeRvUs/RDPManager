using System.Net;
using System.Net.Sockets;
using Xunit;

namespace RDPManager.Rdp.Tests;

public sealed class HostResolverTests
{
    private static readonly IPAddress V4 = IPAddress.Parse("192.0.2.10");

    private static Task<HostResolution> Resolve(string host, string? lastKnown, params Func<IPAddress[]>[] answers)
    {
        var call = 0;
        return HostResolver.ResolveAsync(host, lastKnown, (_, _) => Task.FromResult(answers[Math.Min(call++, answers.Length - 1)]()), TimeSpan.Zero);
    }

    private static IPAddress[] Missed() => throw new SocketException((int)SocketError.HostNotFound);

    [Fact]
    public async Task MissedAnswers_AreRetried() =>
        Assert.Equal(new HostResolution("192.0.2.10", false), await Resolve("pc.local", "192.0.2.99", Missed, Missed, () => [V4]));

    [Fact]
    public async Task AFailureWindowsKeptForAMoment_IsWaitedOut() =>
        Assert.Equal("192.0.2.10", (await Resolve("pc", null, Missed, Missed, Missed, () => [V4])).Address);

    [Fact]
    public async Task WhenNothingAnswers_TheLastKnownAddressIsUsed() =>
        Assert.Equal(new HostResolution("192.0.2.99", true), await Resolve("pc.local", "192.0.2.99", Missed));

    [Theory]
    [InlineData(null)]
    [InlineData("not an address")]
    public async Task WithoutAUsableLastAddress_TheEngineDecides(string? lastKnown) =>
        Assert.Null((await Resolve("pc.local", lastKnown, Missed)).Address);

    [Fact]
    public async Task EmptyAnswer_CountsAsMissed() =>
        Assert.Equal("192.0.2.10", (await Resolve("pc", null, () => [], () => [V4])).Address);

    [Theory]
    [InlineData("192.0.2.1")]
    [InlineData("[2001:db8::1]")]
    [InlineData("  ")]
    public async Task Addresses_AreNotLookedUp(string host) =>
        Assert.Equal(default, await Resolve(host, "192.0.2.99", () => throw new InvalidOperationException("must not be called")));

    [Fact]
    public async Task IPv4_IsPreferred_ThenRoutableIPv6()
    {
        var linkLocal = IPAddress.Parse("fe80::1");
        var routable = IPAddress.Parse("2001:db8::5");
        Assert.Equal("192.0.2.10", (await Resolve("pc", null, () => [linkLocal, routable, V4])).Address);
        Assert.Equal("2001:db8::5", (await Resolve("pc", null, () => [linkLocal, routable])).Address);
        Assert.Equal("fe80::1", (await Resolve("pc", null, () => [linkLocal])).Address);
    }
}
