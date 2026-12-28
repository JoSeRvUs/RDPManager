using Avalonia.Controls;
using Avalonia.Input;
using RDPManager.Desktop.Controls;

namespace RDPManager.Desktop.Views;

/// <summary>A session's light, name, basics and actions, in its own window's title bar and in the full-screen bar.</summary>
public partial class SessionHeader : SessionPart
{
    public SessionHeader() => InitializeComponent();

    /// <summary>The header is a title bar: it moves the window, a double-click maximizes it.</summary>
    public bool MovesWindow
    {
        get => DragArea.IsVisible;
        set => DragArea.IsVisible = value;
    }

    // Windows itself moves the window by the drag area, but then the name would have no tooltip.
    private void OnInfoPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!MovesWindow || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || TopLevel.GetTopLevel(this) is not ChromeWindow window)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            window.ToggleMaximize();
        }
        else
        {
            window.BeginMoveDrag(e);
        }
    }
}
