using System.Net;
using System.Net.Sockets;
using RDPManager.Simulator;
using Xunit;

namespace RDPManager.Rdp.Tests;

/// <summary>The proxy is the measuring instrument of the network tests, so it is tested itself.</summary>
public sealed class FaultProxyTests : IDisposable
{
    private readonly TcpListener _echo = new(IPAddress.Loopback, 0);

    public FaultProxyTests()
    {
        _echo.Start();
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var client = await _echo.AcceptTcpClientAsync();
                    _ = client.GetStream().CopyToAsync(client.GetStream()).ContinueWith(_ => client.Dispose(), TaskScheduler.Default);
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                // Test finished.
            }
        });
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _echo.Dispose();

    private FaultProxy Proxy() => new("127.0.0.1", ((IPEndPoint)_echo.LocalEndpoint).Port);

    private static async Task<byte?> EchoAsync(TcpClient client, byte value, int milliseconds = 3000)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(milliseconds);
        var buffer = new[] { value };
        try
        {
            await client.GetStream().WriteAsync(buffer, timeout.Token);
            await client.GetStream().ReadExactlyAsync(buffer, timeout.Token);
            return buffer[0];
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or EndOfStreamException)
        {
            return null;
        }
    }

    [Fact]
    public async Task PassesData_FreezesAndResumes_ThenCuts()
    {
        await using var proxy = Proxy();
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", proxy.Port, Token);
        Assert.Equal((byte)1, await EchoAsync(client, 1));

        proxy.Freeze();
        await client.GetStream().WriteAsync(new byte[] { 2 }, Token);
        await Task.Delay(200, Token);
        Assert.Equal(0, client.Available);
        proxy.Resume();
        var buffer = new byte[1];
        await client.GetStream().ReadExactlyAsync(buffer, Token);
        Assert.Equal(2, buffer[0]);

        proxy.Cut();
        Assert.Null(await EchoAsync(client, 3));
    }

    [Fact]
    public async Task Refusing_DropsNewConnections()
    {
        await using var proxy = Proxy();
        Assert.Equal("ok", proxy.Execute("refuse"));
        using (var client = new TcpClient())
        {
            await client.ConnectAsync("127.0.0.1", proxy.Port, Token);
            Assert.Null(await EchoAsync(client, 1));
        }

        Assert.Equal("ok", proxy.Execute("accept"));
        using var again = new TcpClient();
        await again.ConnectAsync("127.0.0.1", proxy.Port, Token);
        Assert.Equal((byte)1, await EchoAsync(again, 1));
        Assert.Equal("2", proxy.Execute("count"));
    }
}
