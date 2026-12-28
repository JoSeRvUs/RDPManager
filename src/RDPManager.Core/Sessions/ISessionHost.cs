using RDPManager.Core.Providers;

namespace RDPManager.Core.Sessions;

/// <summary>One RDP control instance. The UI never touches COM directly.</summary>
public interface ISessionHost : IDisposable
{
    event EventHandler? Connected;

    event EventHandler? LoginCompleted;

    /// <summary>The session ended or was lost. A host never reconnects by itself: the app decides and calls <see cref="Connect"/> again.</summary>
    event EventHandler<SessionDisconnectedEventArgs>? Disconnected;

    event EventHandler<string>? StatusChanged;

    /// <summary>
    /// "Be in full screen", never "toggle": Ctrl+Alt+Break inside the session, or the engine following the app's own full
    /// screen.
    /// </summary>
    event EventHandler? FullScreenRequested;

    /// <summary>The engine wants to leave full screen (same two causes as <see cref="FullScreenRequested"/>).</summary>
    event EventHandler? LeaveFullScreenRequested;

    /// <summary>Configure the control from <paramref name="connection"/> and start connecting once the control is ready.</summary>
    void Connect(PreparedConnection connection);

    /// <summary>Disconnect on purpose. The resulting <see cref="Disconnected"/> event has <c>InitiatedLocally = true</c>.</summary>
    void Disconnect();
}

public sealed class SessionDisconnectedEventArgs(int reason, int? extendedReason, string? message, bool initiatedLocally, DisconnectCategory? category = null) : EventArgs
{
    public int Reason { get; } = reason;

    public int? ExtendedReason { get; } = extendedReason;

    /// <summary>Why, in a few words for the user; null when unknown.</summary>
    public string? Message { get; } = message;

    public bool InitiatedLocally { get; } = initiatedLocally;

    /// <summary>What the disconnect means; the host may know better than the codes (e.g. it declined a prompt for us).</summary>
    public DisconnectCategory Category { get; } = category ?? DisconnectClassifier.Classify(reason, extendedReason, initiatedLocally);
}
