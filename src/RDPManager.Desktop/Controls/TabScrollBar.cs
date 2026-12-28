using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace RDPManager.Desktop.Controls;

/// <summary>
/// A thin line under the tabs while not all of them fit: where the strip is, and a handle to drag it by. It lies in the
/// free 4 px below the tabs, so nothing moves when it appears.
/// </summary>
public sealed class TabScrollBar : Control
{
    private const double Thickness = 2;
    private const double MinThumb = 32;

    public static readonly StyledProperty<IBrush?> ThumbProperty = AvaloniaProperty.Register<TabScrollBar, IBrush?>(nameof(Thumb));

    public static readonly StyledProperty<IBrush?> ActiveThumbProperty = AvaloniaProperty.Register<TabScrollBar, IBrush?>(nameof(ActiveThumb));

    private TabStripPanel? _strip;
    private double? _grip;

    static TabScrollBar() => AffectsRender<TabScrollBar>(ThumbProperty, ActiveThumbProperty, IsPointerOverProperty);

    public IBrush? Thumb
    {
        get => GetValue(ThumbProperty);
        set => SetValue(ThumbProperty, value);
    }

    public IBrush? ActiveThumb
    {
        get => GetValue(ActiveThumbProperty);
        set => SetValue(ActiveThumbProperty, value);
    }

    public void Follow(TabStripPanel strip)
    {
        if (_strip == strip)
        {
            return;
        }

        if (_strip is not null)
        {
            _strip.Scrolled -= OnScrolled;
        }

        _strip = strip;
        _strip.Scrolled += OnScrolled;
        OnScrolled(null, EventArgs.Empty);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // takes the mouse beside the line too
        var (start, length) = Line();
        if (length > 0 && (IsPointerOver || _grip is not null ? ActiveThumb : Thumb) is { } brush)
        {
            context.DrawRectangle(brush, null, new Rect(start, Bounds.Height - Thickness - 1, length, Thickness), 1, 1);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var x = e.GetPosition(this).X;
        var (start, length) = Line();
        _grip = x >= start && x <= start + length ? x - start : length / 2; // beside the line: it comes to the pointer
        e.Pointer.Capture(this);
        DragTo(x);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        DragTo(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _grip = null;
        InvalidateVisual();
    }

    private void DragTo(double x)
    {
        var (_, length) = Line();
        if (_grip is { } grip && _strip is { } strip && Bounds.Width > length)
        {
            strip.ScrollTo((x - grip) / (Bounds.Width - length) * (strip.Extent - strip.Viewport));
        }
    }

    private (double Start, double Length) Line()
    {
        if (_strip is not { IsOverflowing: true } strip || Bounds.Width <= 0)
        {
            return default;
        }

        var length = Math.Min(Bounds.Width, Math.Max(MinThumb, Bounds.Width * strip.Viewport / strip.Extent));
        return (strip.Offset / (strip.Extent - strip.Viewport) * (Bounds.Width - length), length);
    }

    private void OnScrolled(object? sender, EventArgs e)
    {
        IsHitTestVisible = _strip is { IsOverflowing: true };
        InvalidateVisual();
    }
}
