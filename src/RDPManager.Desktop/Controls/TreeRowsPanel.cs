using System.Collections.Specialized;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.VisualTree;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Controls;

/// <summary>
/// The rows of the tree, as wide as the widest one. Only rows in sight exist, so the width comes from the data; otherwise it
/// would change while scrolling down.
/// </summary>
public sealed class TreeRowsPanel : VirtualizingStackPanel
{
    /// <summary>Longer names are cut off (the tooltip has all of it), so one of them doesn't make the whole tree wide.</summary>
    public const double MaxNameWidth = 320;

    /// <summary>Arrow or light, icon and the gaps around them.</summary>
    private const double BeforeName = 16 + 6 + 16 + 8;

    /// <summary>The row's margin and padding, and a little air at the end.</summary>
    private const double AroundRow = 24;

    private double? _rowsWidth;

    public TreeRowsPanel() => AddHandler(RequestBringIntoViewEvent, OnRequestBringIntoView);

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        _rowsWidth = null;
        base.OnItemsChanged(items, e);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        return size.WithWidth(Math.Max(size.Width, _rowsWidth ??= WidestRow()));
    }

    private double WidestRow()
    {
        var fontSize = TextElement.GetFontSize(this);
        var widest = 0d;
        foreach (var item in Items)
        {
            if (item is not LibraryNodeViewModel node)
            {
                continue;
            }

            var count = node.CountText.Length;
            var rest = TreeGuides.WidthOf(node.Level) + BeforeName + AroundRow + (count == 0 ? 0 : 8 + (count * 7));
            if (rest + Math.Min(MaxNameWidth, node.Name.Length * fontSize) <= widest)
            {
                continue; // can't be the widest, whatever the letters are
            }

            widest = Math.Max(widest, rest + NameWidth(node));
        }

        return Math.Ceiling(widest);
    }

    private double NameWidth(LibraryNodeViewModel node)
    {
        var typeface = new Typeface(TextElement.GetFontFamily(this));
        var name = new FormattedText(node.Name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, TextElement.GetFontSize(this), Brushes.Black);
        return Math.Min(MaxNameWidth, name.WidthIncludingTrailingWhitespace);
    }

    /// <summary>A row can be wider than the view, so "show this row" would jump to one end of it. Its icon and name count.</summary>
    private void OnRequestBringIntoView(object? sender, RequestBringIntoViewEventArgs e)
    {
        if (e.TargetObject is ListBoxItem { DataContext: LibraryNodeViewModel node })
        {
            var width = BeforeName + NameWidth(node) + AroundRow;
            var view = this.FindAncestorOfType<ScrollViewer>()?.Viewport.Width ?? width;
            e.TargetRect = new Rect(node.Level * TreeGuides.Indent, e.TargetRect.Y, Math.Min(width, view), e.TargetRect.Height);
        }
    }
}
