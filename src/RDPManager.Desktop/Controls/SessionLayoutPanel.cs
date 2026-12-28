using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;

namespace RDPManager.Desktop.Controls;

/// <summary>
/// The session area: as tabs every session gets the whole area, side by side they share a grid (<see cref="Cells"/>). The
/// children never change places or parents, because that would re-create a session's window: only the cells follow <see
/// cref="Order"/>.
/// </summary>
public sealed class SessionLayoutPanel : Panel
{
    public const double Gap = 6;

    /// <summary>Room for the active session's edge inside every cell; its other half lies outside, in the gap.</summary>
    public const double Frame = 1;

    public static readonly StyledProperty<bool> SideBySideProperty =
        AvaloniaProperty.Register<SessionLayoutPanel, bool>(nameof(SideBySide));

    public static readonly StyledProperty<IList?> OrderProperty = AvaloniaProperty.Register<SessionLayoutPanel, IList?>(nameof(Order));

    static SessionLayoutPanel() => AffectsMeasure<SessionLayoutPanel>(SideBySideProperty, OrderProperty);

    public IList? Order
    {
        get => GetValue(OrderProperty);
        set => SetValue(OrderProperty, value);
    }

    public bool SideBySide
    {
        get => GetValue(SideBySideProperty);
        set => SetValue(SideBySideProperty, value);
    }

    /// <summary>
    /// Cells in tab order: as many columns as the square root rounded up, and the last row shares the full width. Whole
    /// pixels only.
    /// </summary>
    public static IReadOnlyList<Rect> Cells(int count, Size area)
    {
        if (count <= 1)
        {
            return [new Rect(area)];
        }

        var columns = (int)Math.Ceiling(Math.Sqrt(count));
        var rows = (int)Math.Ceiling(count / (double)columns);
        var heights = Split(area.Height, rows);
        var cells = new List<Rect>(count);
        for (var row = 0; row < rows; row++)
        {
            var inRow = row < rows - 1 ? columns : count - (columns * (rows - 1));
            var widths = Split(area.Width, inRow);
            for (var column = 0; column < inRow; column++)
            {
                cells.Add(new Rect(widths[column].Start, heights[row].Start, widths[column].Length, heights[row].Length));
            }
        }

        return cells;
    }

    private static (double Start, double Length)[] Split(double total, int parts)
    {
        var step = (total + Gap) / parts;
        var result = new (double Start, double Length)[parts];
        for (var i = 0; i < parts; i++)
        {
            var start = Math.Round(i * step);
            var end = i == parts - 1 ? total : Math.Round((i + 1) * step) - Gap;
            result[i] = (start, Math.Max(0, end - start));
        }

        return result;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var area = new Size(
            double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height);
        var cells = LayoutCells(area);
        foreach (var (child, cell) in InOrder().Zip(cells))
        {
            child.Measure(cell.Size);
        }

        return area;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var cells = LayoutCells(finalSize);
        foreach (var (child, cell) in InOrder().Zip(cells))
        {
            child.Arrange(cell);
        }

        return finalSize;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == OrderProperty)
        {
            if (change.OldValue is INotifyCollectionChanged old)
            {
                old.CollectionChanged -= OnOrderChanged;
            }

            if (change.NewValue is INotifyCollectionChanged order)
            {
                order.CollectionChanged += OnOrderChanged;
            }
        }
    }

    private void OnOrderChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateMeasure();

    private IEnumerable<Control> InOrder() => Order is { } order ? Children.OrderBy(c => order.IndexOf(c.DataContext)) : Children;

    private IReadOnlyList<Rect> LayoutCells(Size area) =>
        SideBySide ? Cells(Children.Count, area) : [.. Enumerable.Repeat(new Rect(area), Children.Count)];
}
