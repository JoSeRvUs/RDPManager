using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace RDPManager.Desktop.Controls;

/// <summary>
/// Session tabs of equal width, shrinking from <see cref="MaxTabWidth"/> to <see cref="MinTabWidth"/>; beyond that the strip
/// scrolls. A selected tab is brought into sight.
/// </summary>
public sealed class TabStripPanel : Panel
{
    public const double MaxTabWidth = 176;
    public const double MinTabWidth = 120;
    public const double Gap = 4;

    private double _tabWidth = MaxTabWidth;
    private double _offset;
    private double _viewport;
    private int _count;
    private bool _showSelected = true;

    static TabStripPanel() => ListBoxItem.IsSelectedProperty.Changed.AddClassHandler<ListBoxItem>((tab, _) =>
    {
        if (tab.GetVisualParent() is TabStripPanel strip)
        {
            strip._showSelected = true;
            strip.InvalidateArrange();
        }
    });

    public event EventHandler? Scrolled;

    public double Offset => _offset;

    public double Extent => Math.Max(0, (Children.Count * Step) - Gap);

    public double Viewport => _viewport;

    public bool IsOverflowing => Extent > _viewport + 0.5;

    private double Step => _tabWidth + Gap;

    public void ScrollTo(double offset)
    {
        var target = Math.Clamp(offset, 0, Math.Max(0, Extent - _viewport));
        if (Math.Abs(target - _offset) > 0.01)
        {
            _offset = target;
            InvalidateArrange();
        }
    }

    /// <summary>The place of the tab at this position; before the first and behind the last tab, the nearest one.</summary>
    public int IndexAt(double x) => Math.Clamp((int)Math.Floor((x + _offset) / Step), 0, Children.Count);

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = Children.Count;
        if (count == 0)
        {
            return default;
        }

        var available = double.IsInfinity(availableSize.Width) ? count * (MaxTabWidth + Gap) : availableSize.Width;
        _tabWidth = Math.Clamp(((available + Gap) / count) - Gap, Math.Clamp(available, 0, MinTabWidth), MaxTabWidth);
        var height = 0d;
        foreach (var child in Children)
        {
            child.Measure(new Size(_tabWidth, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(Math.Min(Extent, available), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var changed = Math.Abs(_viewport - finalSize.Width) > 0.01 || _count != Children.Count;
        (_viewport, _count) = (finalSize.Width, Children.Count);
        if ((_showSelected || changed) && Children.FirstOrDefault(c => c is ListBoxItem { IsSelected: true }) is { } selected)
        {
            // Only as far as the selected tab needs, to either side.
            var start = Children.IndexOf(selected) * Step;
            var least = start + _tabWidth - _viewport;
            _offset = Math.Clamp(_offset, least, Math.Max(start, least));
        }

        _showSelected = false;
        _offset = Math.Clamp(_offset, 0, Math.Max(0, Extent - _viewport));
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Arrange(new Rect(Math.Round((i * Step) - _offset), 0, _tabWidth, finalSize.Height));
        }

        Scrolled?.Invoke(this, EventArgs.Empty);
        return finalSize;
    }
}
