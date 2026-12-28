using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace RDPManager.Desktop.Controls;

/// <summary>
/// The layout of every dialog: title row, optional navigation, content card, and a footer with a hint and the buttons.
/// </summary>
[TemplatePart("PART_Close", typeof(Button))]
public sealed class DialogLayout : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<DialogLayout, string?>(nameof(Title));

    public static readonly StyledProperty<object?> NavigationProperty = AvaloniaProperty.Register<DialogLayout, object?>(nameof(Navigation));

    public static readonly StyledProperty<object?> HintProperty = AvaloniaProperty.Register<DialogLayout, object?>(nameof(Hint));

    public static readonly StyledProperty<object?> ButtonsProperty = AvaloniaProperty.Register<DialogLayout, object?>(nameof(Buttons));

    private Button? _close;

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public object? Navigation
    {
        get => GetValue(NavigationProperty);
        set => SetValue(NavigationProperty, value);
    }

    public object? Hint
    {
        get => GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    public object? Buttons
    {
        get => GetValue(ButtonsProperty);
        set => SetValue(ButtonsProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_close is not null)
        {
            _close.Click -= OnCloseClick;
        }

        _close = e.NameScope.Find<Button>("PART_Close");
        if (_close is not null)
        {
            _close.Click += OnCloseClick;
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            window.Close(false);
        }
    }
}
