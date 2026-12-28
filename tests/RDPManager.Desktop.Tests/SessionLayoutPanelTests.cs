using Avalonia;
using RDPManager.Desktop.Controls;
using Xunit;

namespace RDPManager.Desktop.Tests;

public sealed class SessionLayoutPanelTests
{
    private const double Gap = SessionLayoutPanel.Gap;
    private static readonly Size Area = new(1206, 806);

    [Fact]
    public void OneSession_GetsTheWholeArea() => Assert.Equal([new Rect(Area)], SessionLayoutPanel.Cells(1, Area));

    [Fact]
    public void TwoSessions_AreSideBySide()
    {
        var cells = SessionLayoutPanel.Cells(2, Area);

        Assert.Equal(new Rect(0, 0, 600, 806), cells[0]);
        Assert.Equal(new Rect(600 + Gap, 0, 600, 806), cells[1]);
    }

    [Fact]
    public void ThreeSessions_TwoAbove_AndTheLastOneFillsTheRow()
    {
        var cells = SessionLayoutPanel.Cells(3, Area);

        Assert.Equal(new Rect(0, 0, 600, 400), cells[0]);
        Assert.Equal(new Rect(600 + Gap, 0, 600, 400), cells[1]);
        Assert.Equal(new Rect(0, 400 + Gap, 1206, 400), cells[2]);
    }

    [Theory]
    [InlineData(4, 2, 2)]
    [InlineData(5, 3, 2)]
    [InlineData(6, 3, 2)]
    [InlineData(9, 3, 3)]
    public void MoreSessions_FillAGrid_WithoutOverlapping(int count, int columns, int rows)
    {
        var cells = SessionLayoutPanel.Cells(count, Area);

        Assert.Equal(count, cells.Count);
        Assert.Equal(columns, cells.Count(c => c.Y == 0));
        Assert.Equal(rows, cells.Select(c => c.Y).Distinct().Count());
        Assert.All(cells, c => Assert.True(new Rect(Area).Contains(c.BottomRight - new Vector(0.01, 0.01))));
        for (var i = 0; i < count; i++)
        {
            for (var j = i + 1; j < count; j++)
            {
                Assert.False(cells[i].Intersects(cells[j]), $"cells {i} and {j} overlap");
            }
        }
    }

    [Theory]
    [InlineData(1111, 823)]
    [InlineData(1097, 641)]
    public void Edges_AreWholePixels_SoFramesHaveEvenSides(double width, double height)
    {
        for (var count = 2; count <= 18; count++)
        {
            var cells = SessionLayoutPanel.Cells(count, new Size(width, height));
            Assert.All(cells, c => Assert.True(c.X % 1 == 0 && c.Y % 1 == 0 && c.Width % 1 == 0 && c.Height % 1 == 0, $"{count}: {c}"));
            Assert.Equal((width, height), (cells.Max(c => c.Right), cells.Max(c => c.Bottom)));
            Assert.True(cells.Take(2).Max(c => c.Width) - cells.Take(2).Min(c => c.Width) <= 1);
        }
    }
}
