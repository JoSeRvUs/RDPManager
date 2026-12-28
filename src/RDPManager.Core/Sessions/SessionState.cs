namespace RDPManager.Core.Sessions;

/// <summary>States of a session tab. Transitions are defined in ARCHITECTURE.md §4.</summary>
public enum SessionState
{
    Preparing = 0,
    Connecting,
    Connected,

    /// <summary>The network was lost after signing in; the app is getting the same session back.</summary>
    Reconnecting,
    Disconnected,
    Failed,
    Closed,
}

/// <summary>What a disconnect means for the user (ARCHITECTURE.md §4).</summary>
public enum DisconnectCategory
{
    /// <summary>The connection failed or broke: a signed-in session is restored.</summary>
    Lost = 0,

    /// <summary>The user, an administrator or the server ended the session on purpose: leave it.</summary>
    Ended,

    /// <summary>The server refused the user name or password: ask for them again (in our own prompt).</summary>
    SignInRefused,

    /// <summary>Windows could not verify who the server is: not connected, and trying again would not help.</summary>
    NotVerified,
}
