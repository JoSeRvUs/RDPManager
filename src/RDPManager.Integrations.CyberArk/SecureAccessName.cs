using System.Text.RegularExpressions;

namespace RDPManager.Integrations.CyberArk;

/// <summary>
/// The user name of a Secure Infrastructure Access connection, which tells CyberArk's gateway what to connect to:
/// "secureaccess /i user /s tenant /d domain /a computer /n network /u account /v 12_3".
/// </summary>
public sealed partial record SecureAccessName
{
    private const string Prefix = "secureaccess";

    public string? User { get; init; }

    public string? Tenant { get; init; }

    public required string Computer { get; init; }

    public string? Domain { get; init; }

    public string? Network { get; init; }

    /// <summary>The account on the computer (/u); none: a temporary one.</summary>
    public string? Account { get; init; }

    public string? AccountId { get; init; }

    /// <summary>Null when it is not such a name, or names no computer.</summary>
    public static SecureAccessName? Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = text.Trim();
        if (!text.StartsWith(Prefix + " ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // A value runs to the next switch: network names may contain spaces.
        var values = Switches().Matches(text).ToLookup(m => char.ToLowerInvariant(m.Groups[1].Value[0]), m => m.Groups[2].Value.Trim());
        string? Value(char name) => values[name].FirstOrDefault() is { Length: > 0 } value ? value : null;
        return Value('a') is { } computer
            ? new SecureAccessName
            {
                User = Value('i'),
                Tenant = Value('s'),
                Computer = computer,
                Domain = Value('d'),
                Network = Value('n'),
                Account = Value('u'),
                AccountId = Value('v'),
            }
            : null;
    }

    /// <summary>Adds the network to a name that doesn't have one, behind the computer as CyberArk's portal does.</summary>
    public static string WithNetwork(string text, string? network)
    {
        if (string.IsNullOrWhiteSpace(network) || Parse(text) is not { Network: null })
        {
            return text;
        }

        var computer = Switches().Matches(text).First(m => m.Groups[1].Value is "a" or "A");
        var end = computer.Index + computer.Value.TrimEnd().Length;
        return $"{text[..end]} /n {network.Trim()}{text[end..]}";
    }

    [GeneratedRegex(@"(?<=\s)/([A-Za-z])(?=\s|$)((?:(?!\s/[A-Za-z](?:\s|$)).)*)")]
    private static partial Regex Switches();
}
