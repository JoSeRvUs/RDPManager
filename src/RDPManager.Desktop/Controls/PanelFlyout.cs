using Avalonia.Controls;

namespace RDPManager.Desktop.Controls;

/// <summary>A panel under a button of the title bar: as far below it as a session's card, flush with the button's right edge.</summary>
public sealed class PanelFlyout : Flyout
{
    /// <summary>From the bottom of a 28 px button to the panel; 4 px below the title bar.</summary>
    public const double Gap = 8;

    public PanelFlyout()
    {
        Placement = PlacementMode.BottomEdgeAlignedRight;
        VerticalOffset = Gap;
    }
}
