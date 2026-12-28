using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace RDPManager.Desktop.Controls;

/// <summary>
/// Base of every window: the client area extends into our own 36 px title bar, while Windows keeps the frame, shadow,
/// resizing and snapping. Elements in the bar declare their role with WindowDecorationProperties.ElementRole.
/// </summary>
public class ChromeWindow : Window
{
    public static readonly StyledProperty<bool> IsMaximizedProperty = AvaloniaProperty.Register<ChromeWindow, bool>(nameof(IsMaximized));

    public ChromeWindow()
    {
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = 36;

        // Our own top bar provides title, tabs and caption buttons; Avalonia must not draw its own on top.
        Avalonia.Controls.Chrome.WindowDrawnDecorations.SetTitleBarDecorations(this, Avalonia.Controls.Chrome.TitleBarDecorations.None);
        Resized += (_, _) => UpdateMaximizedPadding();
    }

    public bool IsMaximized
    {
        get => GetValue(IsMaximizedProperty);
        private set => SetValue(IsMaximizedProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Window);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
        {
            UpdateMaximizedPadding();

            // The platform reports the new off-screen margin after the state change.
            Dispatcher.UIThread.Post(UpdateMaximizedPadding, DispatcherPriority.Render);
        }
    }

    /// <summary>A maximized window extends past the screen edge by the frame width; pad the content back into view.</summary>
    private void UpdateMaximizedPadding()
    {
        IsMaximized = WindowState == WindowState.Maximized;
        var padding = IsMaximized ? OffScreenMargin : default;
        if (Padding != padding)
        {
            Padding = padding;
        }
    }

    public void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
