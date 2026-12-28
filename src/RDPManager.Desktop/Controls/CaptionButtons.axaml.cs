using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace RDPManager.Desktop.Controls;

public partial class CaptionButtons : StackPanel
{
    private ChromeWindow? _window;

    public CaptionButtons() => InitializeComponent();

    public string CloseTip
    {
        get => ToolTip.GetTip(CloseButton) as string ?? string.Empty;
        set => ToolTip.SetTip(CloseButton, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as ChromeWindow;
        if (_window is not null)
        {
            _window.PropertyChanged += OnWindowPropertyChanged;
            ShowState();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_window is not null)
        {
            _window.PropertyChanged -= OnWindowPropertyChanged;
            _window = null;
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ChromeWindow.IsMaximizedProperty)
        {
            ShowState();
        }
    }

    private void ShowState()
    {
        var maximized = _window is { IsMaximized: true };
        Maximize.Content = maximized ? "\uE923" : "\uE922";
        ToolTip.SetTip(Maximize, maximized ? "Restore" : "Maximize");
    }

    private void OnMinimize(object? sender, RoutedEventArgs e)
    {
        if (_window is not null)
        {
            _window.WindowState = WindowState.Minimized;
        }
    }

    private void OnMaximize(object? sender, RoutedEventArgs e) => _window?.ToggleMaximize();

    private void OnClose(object? sender, RoutedEventArgs e) => _window?.Close();
}
