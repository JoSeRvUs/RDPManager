using System.Net;
using System.Net.Sockets;

namespace RDPManager.Rdp;

/// <summary>Where to connect for a host name.</summary>
/// <param name="Address">The address, or null when the host is already an address or can't be resolved.</param>
/// <param name="IsLastKnown">True when the name didn't resolve and the last known address is used instead.</param>
public readonly record struct HostResolution(string? Address, bool IsLastKnown);

/// <summary>
/// Resolves host names with the full Windows resolver (DNS, LLMNR, mDNS, hosts file); the RDP engine only asks DNS. Multicast
/// answers are sometimes missed and Windows keeps a failed answer for a moment, so the lookup is repeated with growing
/// pauses, then the last known address is used.
/// </summary>
public static class HostResolver
{
    private const int Attempts = 4;
    private static readonly TimeSpan OverallTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(300);

    public static Task<HostResolution> ResolveAsync(string host, string? lastKnownAddress) =>
        ResolveAsync(host, lastKnownAddress, Dns.GetHostAddressesAsync, RetryDelay);

    internal static async Task<HostResolution> ResolveAsync(
        string host,
        string? lastKnownAddress,
        Func<string, CancellationToken, Task<IPAddress[]>> lookup,
        TimeSpan retryDelay)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(lookup);
        var name = host.Trim();
        if (name.Length == 0 || IPAddress.TryParse(name.Trim('[', ']'), out _))
        {
            return default;
        }

        using var overall = new CancellationTokenSource(OverallTimeout);
        for (var attempt = 1; attempt <= Attempts && !overall.IsCancellationRequested; attempt++)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(overall.Token);
                timeout.CancelAfter(AttemptTimeout);
                if (Best(await lookup(name, timeout.Token).ConfigureAwait(false)) is { } best)
                {
                    return new HostResolution(best.ToString(), IsLastKnown: false);
                }
            }
            catch (ArgumentException)
            {
                return default; // not a valid host name: retrying can't help, the engine reports it
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                // Missed or late answer: try again below.
            }

            if (attempt < Attempts)
            {
                await Task.Delay(retryDelay * (attempt * attempt)).ConfigureAwait(false);
            }
        }

        // Without any address the engine tries (and reports) on its own.
        return IPAddress.TryParse(lastKnownAddress, out _) ? new HostResolution(lastKnownAddress, IsLastKnown: true) : default;
    }

    /// <summary>How long a computer takes to accept a TCP connection; null when nothing answers within the time.</summary>
    public static async Task<TimeSpan?> MeasurePortAsync(string address, int port, TimeSpan timeout)
    {
        using var limit = new CancellationTokenSource(timeout);
        using var client = new TcpClient();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await client.ConnectAsync(address, port, limit.Token).ConfigureAwait(false);
            return watch.Elapsed;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException)
        {
            return null;
        }
    }

    private static IPAddress? Best(IPAddress[] addresses) =>
        addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
        ?? addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetworkV6 && !a.IsIPv6LinkLocal)
        ?? addresses.FirstOrDefault();
}
