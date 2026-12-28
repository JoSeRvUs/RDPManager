namespace RDPManager.Integrations.CyberArk;

/// <summary>What to connect to through Secure Infrastructure Access, and with which account of the vault.</summary>
/// <param name="Computer">The computer's address.</param>
/// <param name="AccountId">The account's number in the vault; null: CyberArk makes a temporary account.</param>
/// <param name="UserName">The account's user name; wanted together with the number.</param>
/// <param name="Domain">The account's domain; null for an account of the computer.</param>
/// <param name="Network">CyberArk's name of the computer's network, where there are several.</param>
public sealed record InfrastructureAccessTarget(string Computer, string? AccountId, string? UserName, string? Domain, string? Network);

/// <summary>
/// The .rdp file of Secure Infrastructure Access: a gateway in CyberArk's cloud and a short-lived token as the start program.
/// Used at once, never kept or logged.
/// </summary>
public sealed record InfrastructureAccessConnection
{
    public required string Server { get; init; }

    public required int Port { get; init; }

    public required string UserName { get; init; }

    public required string GatewayHost { get; init; }

    public required int GatewayPort { get; init; }

    public required string GatewayToken { get; init; }

    /// <summary>Carries the user's token ("/sso ...").</summary>
    public string? StartProgram { get; init; }

    /// <summary>False when the file switches CredSSP off.</summary>
    public bool UsesCredSsp { get; init; } = true;

    /// <summary>The computer behind the gateway, from the user name.</summary>
    public required SecureAccessName Target { get; init; }

    public override string ToString() => $"{Target.Computer} through {GatewayHost} (token: ***)";

    /// <summary>
    /// Null when the file is not from Secure Infrastructure Access. Both addresses must be CyberArk's own gateways: such
    /// files are sent around, and anything else would receive the user's token.
    /// </summary>
    public static InfrastructureAccessConnection? Parse(string content)
    {
        var values = ConnectionFile.Read(content);
        string Text(string key) => values.GetValueOrDefault(key, string.Empty).Trim();

        var (server, port) = ConnectionFile.SplitAddress(Text("full address"), ConnectionFile.RdpPort);
        var (gateway, gatewayPort) = ConnectionFile.SplitAddress(Text("gatewayhostname"), ConnectionFile.GatewayPort);
        if (!CyberArkTenant.IsGatewayHost(server) || !CyberArkTenant.IsGatewayHost(gateway)
            || Text("gatewayaccesstoken") is not { Length: > 0 } token
            || SecureAccessName.Parse(Text("username")) is not { } target)
        {
            return null;
        }

        return new InfrastructureAccessConnection
        {
            Server = server,
            Port = int.TryParse(Text("server port"), out var p) && p is > 0 and <= 65535 ? p : port,
            UserName = Text("username"),
            GatewayHost = gateway,
            GatewayPort = gatewayPort,
            GatewayToken = token,
            StartProgram = Text("alternate shell").Length > 0 ? values["alternate shell"] : null,
            UsesCredSsp = Text("enablecredsspsupport") != "0",
            Target = target,
        };
    }
}
