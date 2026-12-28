using RDPManager.Core.Sessions;
using Xunit;

namespace RDPManager.Core.Tests.Sessions;

public sealed class DisconnectClassifierTests
{
    [Theory]
    [InlineData(1, 0)]    // here
    [InlineData(2, 0)]    // in the session
    [InlineData(3, null)] // by the server, no details
    [InlineData(3, 0)]
    [InlineData(3, 1)]    // by an administrator (also: the Remote Desktop service restarts)
    [InlineData(3, 3)]    // idle limit
    [InlineData(3, 5)]    // taken over by another connection
    [InlineData(2308, 5)]
    [InlineData(3, 12)]   // signed out
    [InlineData(3, 29)]   // shut down
    public void DeliberateEnd_IsFinal(int reason, int? extended) =>
        Assert.Equal(DisconnectCategory.Ended, DisconnectClassifier.Classify(reason, extended, initiatedLocally: false));

    [Theory]
    [InlineData(2308)]
    [InlineData(2825)]
    [InlineData(99999)]
    public void OurOwnDisconnect_IsAlwaysFinal(int reason) =>
        Assert.Equal(DisconnectCategory.Ended, DisconnectClassifier.Classify(reason, 26, initiatedLocally: true));

    [Theory]
    [InlineData(2055)]
    [InlineData(2825)]
    [InlineData(3847)]
    public void RefusedSignIn_AsksAgain(int reason) =>
        Assert.Equal(DisconnectCategory.SignInRefused, DisconnectClassifier.Classify(reason, 0, initiatedLocally: false));

    [Theory]
    [InlineData(2308, 0)]     // cut line
    [InlineData(2308, 7)]
    [InlineData(264, 0)]      // timeout
    [InlineData(3, 26)]       // the server restarts (Windows 11, seen 2026-12-16)
    [InlineData(99999, null)] // codes nobody knows yet
    [InlineData(3, 4711)]
    public void EverythingElse_IsALostConnection(int reason, int? extended) =>
        Assert.Equal(DisconnectCategory.Lost, DisconnectClassifier.Classify(reason, extended, initiatedLocally: false));

    [Theory]
    [InlineData(3, 5, "Taken over by another connection")] // the server's own reason is the more exact one
    [InlineData(2055, 0, "User name or password incorrect")]
    [InlineData(2055, null, "User name or password incorrect")]
    [InlineData(260, 0, "Host not found")]
    [InlineData(0x03000008, 0, "Gateway error (code 0x03000008)")]
    [InlineData(99999, 4711, null)]
    public void TheReason_IsAFewWords(int reason, int? extended, string? expected) =>
        Assert.Equal(expected, DisconnectClassifier.Describe(reason, extended));
}
