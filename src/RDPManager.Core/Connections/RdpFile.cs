namespace RDPManager.Core.Connections;

/// <summary>
/// A connection read from a Remote Desktop file. Such files are sent around, so the content is not trusted: it can only share
/// less of this computer than the defaults, never more. Passwords in the file are ignored.
/// </summary>
public sealed record RdpFile
{
    /// <summary>The connection, or null when the app can't make it (<see cref="Problem"/> says why).</summary>
    public ConnectionEntry? Entry { get; private init; }

    public string? Problem { get; private init; }

    /// <summary>What the file wanted to share with the remote computer and was not taken over ("drives", ...).</summary>
    public IReadOnlyList<string> NotShared { get; private init; } = [];

    public static RdpFile Parse(string content, string name)
    {
        ArgumentNullException.ThrowIfNull(content);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in content.Split('\n'))
        {
            if (line.Split(':', 3) is [var key, _, var value])
            {
                values[key.Trim()] = value.Trim();
            }
        }

        string Text(string key) => values.GetValueOrDefault(key, string.Empty);
        bool Is(string key, string value) => Text(key) == value;

        if (HostAddress.Parse(Text("full address")) is not { } address)
        {
            return new RdpFile { Problem = "no valid address" };
        }

        if (Is("remoteapplicationmode", "1") || Text("alternate shell").Length > 0)
        {
            return new RdpFile { Problem = "RemoteApp" };
        }

        if (Text("loadbalanceinfo").Length > 0)
        {
            return new RdpFile { Problem = "connection broker" };
        }

        var user = Text("username").Split('\\', 2);
        var domain = user.Length == 2 ? user[0] : Text("domain");
        var gateway = Text("gatewayusagemethod") is "1" or "2" ? HostAddress.Parse(Text("gatewayhostname")) : null;
        var notShared = new List<string>();
        Wants("drives", Text("drivestoredirect").Length > 0 || Is("redirectdrives", "1"));
        Wants("printers", Is("redirectprinters", "1"));
        Wants("smart cards", Is("redirectsmartcards", "1"));
        Wants("microphone", Is("audiocapturemode", "1"));

        return new RdpFile
        {
            NotShared = notShared,
            Entry = new ConnectionEntry
            {
                Id = Guid.NewGuid(),
                Name = name,
                Host = address.Host,
                Port = int.TryParse(Text("server port"), out var port) && port is > 0 and <= 65535 ? port : address.Port,
                UserName = user[^1].Length > 0 ? user[^1] : null,
                Domain = domain.Length > 0 ? domain : null,
                Overrides = new ConnectionSettings
                {
                    RedirectClipboard = Is("redirectclipboard", "0") ? false : null,
                    RedirectAudioPlayback = Text("audiomode") is "1" or "2" ? false : null,
                    ConnectToConsole = Is("administrative session", "1") ? true : null,
                    UseAllMonitors = Is("use multimon", "1") ? true : null,
                    ServerAuthentication = Is("authentication level", "1") ? ServerAuthenticationMode.Require : null,
                    GatewayHost = gateway?.Host,
                    GatewayPort = gateway is { } g && g.Port != ConnectionEntry.DefaultRdpPort ? g.Port : null,
                },
            },
        };

        void Wants(string what, bool wanted)
        {
            if (wanted)
            {
                notShared.Add(what);
            }
        }
    }
}
