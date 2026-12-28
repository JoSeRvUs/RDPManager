using RDPManager.Desktop.Services;
using Xunit;

namespace RDPManager.Desktop.Tests;

public sealed class ProtectedSecretTests
{
    [Theory]
    [InlineData("")]
    [InlineData("12345678")] // exactly one block
    [InlineData("Grüße aus Südtirol €")]
    public void Secret_ComesBackUnchanged_EveryTime(string value)
    {
        using var secret = new ProtectedSecret(value);
        Assert.Equal(value, secret.Reveal());
        Assert.Equal(value, secret.Reveal());
        Assert.Equal("***", secret.ToString());
    }

    [Fact]
    public void DisposedSecret_IsGone()
    {
        var secret = new ProtectedSecret("x");
        secret.Dispose();
        Assert.Throws<ObjectDisposedException>(secret.Reveal);
    }
}
