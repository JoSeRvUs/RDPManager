namespace RDPManager.Integrations.CyberArk;

/// <summary>Reads the .rdp files CyberArk makes (lines of "name:type:value").</summary>
internal static class ConnectionFile
{
    public const int RdpPort = 3389;
    public const int GatewayPort = 443;

    public static Dictionary<string, string> Read(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in content.Split('\n'))
        {
            if (line.Split(':', 3) is [var key, _, var value])
            {
                values.TryAdd(key.Trim(), value.TrimEnd()); // a start program may begin with a space
            }
        }

        return values;
    }

    public static (string Host, int Port) SplitAddress(string address, int defaultPort)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.StartsWith('['))
        {
            var end = address.IndexOf(']', StringComparison.Ordinal);
            if (end < 0)
            {
                return (string.Empty, defaultPort);
            }

            return (address[1..end], PortOf(address[(end + 1)..]) ?? defaultPort);
        }

        var colon = address.LastIndexOf(':');
        return colon > 0 && address.IndexOf(':', StringComparison.Ordinal) == colon && PortOf(address[colon..]) is { } port
            ? (address[..colon], port)
            : (address, defaultPort);
    }

    private static int? PortOf(string text) =>
        text.StartsWith(':') && int.TryParse(text[1..], out var port) && port is > 0 and <= 65535 ? port : null;
}
