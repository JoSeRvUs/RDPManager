using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Controls;

/// <summary>
/// The indent of a tree row and the lines that connect it. Drawn directly, without child visuals, so rows stay cheap.
/// </summary>
public sealed class TreeGuides : Control
{
    public const double RowPadding = 8;
    public const double Indent = 22;

    /// <summary>Half of the arrow's 16 px column: lines run through its centre.</summary>
    private const double ArrowCentre = 8;

    /// <summary>From a branch line to the arrow, or to the icon of a row without one.</summary>
    private const double ToArrow = Indent - 6;
    private const double ToIcon = Indent + 10;

    private const double Corner = 5;

    public static readonly StyledProperty<LibraryNodeViewModel?> NodeProperty =
        AvaloniaProperty.Register<TreeGuides, LibraryNodeViewModel?>(nameof(Node));

    public static readonly StyledProperty<bool> IsExpandedProperty = AvaloniaProperty.Register<TreeGuides, bool>(nameof(IsExpanded));

    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<TreeGuides, IBrush?>(nameof(Stroke));

    static TreeGuides()
    {
        AffectsMeasure<TreeGuides>(NodeProperty);
        AffectsRender<TreeGuides>(NodeProperty, IsExpandedProperty, StrokeProperty);
    }

    public LibraryNodeViewModel? Node
    {
        get => GetValue(NodeProperty);
        set => SetValue(NodeProperty, value);
    }

    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    /// <summary>The width before the content of a row at this level.</summary>
    public static double WidthOf(int level) => RowPadding + (level * Indent);

    protected override Size MeasureOverride(Size availableSize) => new(WidthOf(Node?.Level ?? 0), 0);

    public override void Render(DrawingContext context)
    {
        if (Stroke is not { } stroke || Node is not { } node)
        {
            return;
        }

        var (height, middle) = (Bounds.Height, Math.Floor(Bounds.Height / 2));
        if (IsExpanded && node.HasChildren)
        {
            context.FillRectangle(stroke, new Rect(WidthOf(node.Level) + ArrowCentre, middle + 8, 1, height - middle - 8));
        }

        if (node.Level == 0)
        {
            return;
        }

        var x = WidthOf(node.Level - 1) + ArrowCentre;
        var end = x + (node.HasChildren ? ToArrow : ToIcon);
        if (node.IsLastChild)
        {
            // Down and round the corner; on half pixels, so the straight parts are as sharp as the other lines.
            var branch = new StreamGeometry();
            using (var path = branch.Open())
            {
                path.BeginFigure(new Point(x + 0.5, 0), isFilled: false);
                path.LineTo(new Point(x + 0.5, middle + 0.5 - Corner));
                path.ArcTo(new Point(x + 0.5 + Corner, middle + 0.5), new Size(Corner, Corner), 0, isLargeArc: false, SweepDirection.CounterClockwise);
                path.LineTo(new Point(end, middle + 0.5));
                path.EndFigure(isClosed: false);
            }

            context.DrawGeometry(null, new Pen(stroke), branch);
        }
        else
        {
            context.FillRectangle(stroke, new Rect(x, 0, 1, height));
            context.FillRectangle(stroke, new Rect(x + 1, middle, end - x - 1, 1));
        }

        for (var above = node.Parent; above is { Level: > 0 }; above = above.Parent)
        {
            if (!above.IsLastChild)
            {
                context.FillRectangle(stroke, new Rect(WidthOf(above.Level - 1) + ArrowCentre, 0, 1, height));
            }
        }
    }
}
