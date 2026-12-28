using Avalonia;
using Avalonia.Controls;
using RDPManager.Core.Sessions;

namespace RDPManager.Rdp;

/// <summary>The line to the remote computer, as the engine measured it.</summary>
/// <param name="Level">1 (poor) to 4 (excellent); 0 is unknown.</param>
/// <param name="KilobitsPerSecond">The bandwidth.</param>
/// <param name="RoundTripMilliseconds">The round-trip time.</param>
public readonly record struct NetworkQuality(int Level, int KilobitsPerSecond, int RoundTripMilliseconds);

/// <summary>An <see cref="ISessionHost"/> with a view, as a session tab needs it (faked in the UI tests).</summary>
public interface IRdpSessionHost : ISessionHost
{
    /// <summary>The engine's window exists and is initialised (it may be hidden from now on).</summary>
    event EventHandler? EngineReady;

    event EventHandler<PixelSize>? RemoteSizeChanged;

    event EventHandler<NetworkQuality>? NetworkChanged;

    event EventHandler<string>? Diagnostic;

    /// <summary>The Avalonia control to place in the layout. Nothing may be drawn over it (airspace, UI-UX.md §2).</summary>
    Control View { get; }

    nint WindowHandle { get; }

    void Focus();

    bool SendCtrlAltDel();
}
