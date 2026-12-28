namespace RDPManager.Integrations.CyberArk;

/// <summary>
/// The PSM server and the one-time ticket from the .rdp file that <c>PSMConnect</c> returns. Used at once, never kept or
/// logged.
/// </summary>
public sealed record PsmConnection(string Server, int Port, string UserName, string StartProgram)
{
    public override string ToString() => $"{Server}:{Port} (ticket: ***)";

    /// <summary>Reads the lines "name:type:value" of the file. Returns null when the server or the ticket is missing.</summary>
    public static PsmConnection? Parse(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var values = ConnectionFile.Read(content);
        var address = values.GetValueOrDefault("full address", string.Empty);
        var (host, port) = ConnectionFile.SplitAddress(address, ConnectionFile.RdpPort);
        if (int.TryParse(values.GetValueOrDefault("server port"), out var serverPort) && serverPort is > 0 and <= 65535)
        {
            port = serverPort;
        }

        // The ticket is the alternate shell ("PSM@..."); the user name is the same ticket or a PSM user.
        var ticket = values.GetValueOrDefault("alternate shell", string.Empty);
        var user = values.GetValueOrDefault("username", string.Empty);
        if (host.Length == 0 || ticket.Length == 0)
        {
            return null;
        }

        return new PsmConnection(host, port, user.Length > 0 ? user : ticket, ticket);
    }
}
