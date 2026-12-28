using System.Globalization;

namespace RDPManager.Core.Connections;

public static class HostAddress
{
    /// <summary>"host", "host:port" or "[v6]:port"; null when the text can't be a host name.</summary>
    public static (string Host, int Port)? Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = text.Trim();
        if (text.Length == 0 || text.Any(char.IsWhiteSpace) || !text.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or ':' or '[' or ']'))
        {
            return null;
        }

        var port = ConnectionEntry.DefaultRdpPort;
        var host = text;
        var colon = text.LastIndexOf(':');
        var singleColon = colon > 0 && text.IndexOf(':', StringComparison.Ordinal) == colon;
        var bracketedWithPort = text.StartsWith('[') && text.Contains("]:", StringComparison.Ordinal);
        if (singleColon || bracketedWithPort)
        {
            if (!int.TryParse(text[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535)
            {
                return null;
            }

            host = text[..colon].Trim('[', ']');
        }

        return host.Length == 0 ? null : (host, port);
    }
}
