namespace RDPManager.Core.Sessions;

/// <summary>
/// Decides what a disconnect means. Only codes that need a special reaction are known here; everything else is a lost
/// connection.
/// </summary>
public static class DisconnectClassifier
{
    /// <param name="reason">The discReason code (IMsTscAxEvents::OnDisconnected).</param>
    /// <param name="extendedReason">The ExtendedDisconnectReasonCode (MS-RDPBCGR 2.2.5.1.1), if known.</param>
    /// <param name="initiatedLocally">True when this app asked the control to disconnect.</param>
    public static DisconnectCategory Classify(int reason, int? extendedReason, bool initiatedLocally)
    {
        var ended = initiatedLocally
            || reason is 1 or 2                                  // by the user, here or in the session
            || extendedReason is (>= 1 and <= 5) or 11 or 12     // administrator, time limit, taken over elsewhere, signed out
            || extendedReason is 29                              // the server shuts down
            || (reason is 3 && extendedReason is null or 0);     // by the server, without saying why
        if (ended)
        {
            return DisconnectCategory.Ended;
        }

        // Wrong password, account restricted or locked, password expired, password must be changed.
        return reason is 2055 or 2825 or 3335 or 3591 or 3847 ? DisconnectCategory.SignInRefused : DisconnectCategory.Lost;
    }

    /// <summary>Why, in a few words. Windows' own texts are paragraphs; the host writes them to the log. Null when unknown.</summary>
    public static string? Describe(int reason, int? extendedReason) => (extendedReason, reason) switch
    {
        // ERRINFO codes sent by the server (MS-RDPBCGR 2.2.5.1.1): more exact than the reason.
        (1 or 2, _) => "Ended by administrator",
        (3, _) => "Idle time limit",
        (4, _) => "Session time limit",
        (5, _) => "Taken over by another connection",
        (6, _) => "Server out of memory",
        (7, _) => "Denied by server",
        (9, _) => "No Remote Desktop permission",
        (10, _) => "New sign-in required by server",
        (11, _) => "Disconnected in session",
        (12, _) => "Signed out",
        (25 or 29, _) => "Server shutdown",
        (26, _) => "Server restart",
        (>= 256 and <= 267, _) => "Remote Desktop licensing error",

        // IMsTscAxEvents::OnDisconnected
        (_, 2) => "Disconnected in session",
        (_, 3) => "Ended by server",
        (_, 260 or 520) => "Host not found",
        (_, 264 or 1796) => "Timeout",
        (_, 516) => "Unreachable",
        (_, 772 or 1028 or 2308) => "Connection lost",
        (_, 2055) => "User name or password incorrect",
        (_, 2567) => "Unknown user",
        (_, 2823) => "Account disabled",
        (_, 2825) => "NLA required by server",
        (_, 3079) => "Account restricted",
        (_, 3335) => "Account locked",
        (_, 3591) => "Account expired",
        (_, 3847) => "Password expired",
        (_, 4615) => "Password change required",
        (_, 5639) => "Credential delegation blocked by policy",
        (_, 6151) => "No domain controller reachable",
        (_, 6919) => "Server certificate expired or invalid",
        (_, 7175) => "Smart card PIN incorrect",
        (_, 8455) => "New sign-in required by server",
        (_, 8711) => "Smart card blocked",
        _ when reason >> 24 == 3 => $"Gateway error (code 0x{reason:X8})",
        _ => null,
    };
}
