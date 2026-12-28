using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace RDPManager.Desktop.Tests;

internal enum DesktopContent
{
    Performance,
    Terminal,
    Database,
    Events,
}

/// <summary>A made-up remote desktop for the pictures of the documentation: no real computer is ever shown.</summary>
internal sealed class DrawnDesktop(string name, DesktopContent content) : Control
{
    private static readonly IBrush Surface = Brush("#F7F7F8");
    private static readonly IBrush Bar = Brush("#E9E9EC");
    private static readonly IBrush Ink = Brush("#27272A");
    private static readonly IBrush Faint = Brush("#8A8A93");
    private static readonly Typeface Text = new("Segoe UI");
    private static readonly Typeface Mono = new("Consolas");
    private double _unit = 1;

    private static SolidColorBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        _unit = Math.Clamp(size.Width / 1000, 0.5, 1);
        context.FillRectangle(
            new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = [new GradientStop(Color.Parse("#30475E"), 0), new GradientStop(Color.Parse("#4C6E8A"), 0.55), new GradientStop(Color.Parse("#22303D"), 1)],
            },
            new Rect(size));

        var task = new Rect(0, size.Height - (40 * _unit), size.Width, 40 * _unit);
        context.FillRectangle(Brush("#E61C2127"), task);
        for (var i = 0; i < 5; i++)
        {
            context.FillRectangle(Brush(i == 2 ? "#F4F4F5" : "#8FA3B5"), new Rect((size.Width / 2) + ((i - 2.5) * 38 * _unit), task.Y + (12 * _unit), 16 * _unit, 16 * _unit), (float)(3 * _unit));
        }

        Write(context, "09:41", new Point(size.Width - (54 * _unit), task.Y + (12 * _unit)), 12, Brush("#F4F4F5"));
        Write(context, name, new Point(16 * _unit, 12 * _unit), 13, Brush("#D9E2EA"));

        var window = new Rect(size.Width * 0.08, size.Height * 0.11, size.Width * 0.84, size.Height * 0.72);
        context.DrawRectangle(Surface, null, window, 8 * _unit, 8 * _unit, new BoxShadows(new BoxShadow { Blur = 28, OffsetY = 8, Color = Color.Parse("#70000000") }));
        using (context.PushClip(new RoundedRect(window, 8 * _unit)))
        {
            context.FillRectangle(content == DesktopContent.Terminal ? Brush("#0C0F13") : Surface, window);
            context.FillRectangle(content == DesktopContent.Terminal ? Brush("#20262D") : Bar, window.WithHeight(32 * _unit));
            var title = content switch
            {
                DesktopContent.Performance => "Resource overview",
                DesktopContent.Terminal => "Administrator: PowerShell",
                DesktopContent.Database => "Query 1  -  master",
                _ => "Event log",
            };
            Write(context, title, window.TopLeft + new Point(14 * _unit, 8 * _unit), 12, content == DesktopContent.Terminal ? Brush("#E4E4E7") : Ink);
            var inner = new Rect(window.X + (16 * _unit), window.Y + (46 * _unit), window.Width - (32 * _unit), window.Height - (60 * _unit));
            switch (content)
            {
                case DesktopContent.Performance:
                    DrawCharts(context, inner);
                    break;
                case DesktopContent.Terminal:
                    DrawTerminal(context, inner);
                    break;
                case DesktopContent.Database:
                    DrawLines(context, inner, ["SELECT  name, state_desc, recovery_model_desc", "FROM    sys.databases", "ORDER BY name;"], Mono, 13, 20);
                    DrawTable(context, new Rect(inner.X, inner.Y + (78 * _unit), inner.Width, inner.Height - (78 * _unit)), ["name", "state", "recovery"],
                        [["CRM", "ONLINE", "FULL"], ["Finance", "ONLINE", "FULL"], ["Inventory", "ONLINE", "FULL"], ["master", "ONLINE", "SIMPLE"], ["Reporting", "ONLINE", "SIMPLE"], ["tempdb", "ONLINE", "SIMPLE"]]);
                    break;
                default:
                    DrawTable(context, inner, ["Level", "Time", "Source"],
                        [["Information", "09:40:12", "Service Control Manager"], ["Information", "09:38:55", "Time-Service"], ["Warning", "09:31:07", "DNS Client Events"], ["Information", "09:30:00", "Backup"], ["Information", "09:12:41", "GroupPolicy"], ["Information", "08:59:58", "Winlogon"], ["Information", "08:45:10", "WindowsUpdateClient"]]);
                    break;
            }
        }
    }

    private void DrawCharts(DrawingContext context, Rect area)
    {
        (string Name, string Value, double Level, int Seed)[] charts = [("CPU", "18 %", 0.25, 3), ("Memory", "41 %", 0.5, 7), ("Disk", "6 %", 0.12, 11), ("Network", "84 Mbit/s", 0.4, 19)];
        var gap = 14 * _unit;
        var cell = new Size((area.Width - gap) / 2, (area.Height - gap) / 2);
        for (var i = 0; i < charts.Length; i++)
        {
            var box = new Rect(area.X + (i % 2 * (cell.Width + gap)), area.Y + (i / 2 * (cell.Height + gap)), cell.Width, cell.Height);
            context.FillRectangle(Brushes.White, box, (float)(6 * _unit));
            Write(context, charts[i].Name, box.TopLeft + new Point(12 * _unit, 8 * _unit), 13, Ink);
            Write(context, charts[i].Value, box.TopLeft + new Point(12 * _unit, 28 * _unit), 12, Faint);
            var line = new StreamGeometry();
            using (var pen = line.Open())
            {
                const int steps = 48;
                for (var s = 0; s <= steps; s++)
                {
                    var wave = (Math.Sin((s * 0.42) + charts[i].Seed) * 0.35) + (Math.Sin((s * 0.97) + (charts[i].Seed * 2)) * 0.25);
                    var point = new Point(box.X + (box.Width * s / steps), box.Bottom - (box.Height * charts[i].Level * (0.75 + (wave * 0.5))) - (4 * _unit));
                    if (s == 0)
                    {
                        pen.BeginFigure(point, isFilled: false);
                    }
                    else
                    {
                        pen.LineTo(point);
                    }
                }

                pen.EndFigure(isClosed: false);
            }

            context.DrawGeometry(null, new Pen(Brush("#4C6E8A"), 1.6 * _unit), line);
        }
    }

    private void DrawTerminal(DrawingContext context, Rect area) => DrawLines(
        context,
        area,
        [
            @"PS C:\> hostname", name, string.Empty,
            @"PS C:\> Get-Service W32Time, DNS, Netlogon", string.Empty,
            "Status   Name       DisplayName", "------   ----       -----------",
            "Running  DNS        DNS Server", "Running  Netlogon   Netlogon", "Running  W32Time    Windows Time", string.Empty,
            @"PS C:\> _",
        ],
        Mono, 14, 21, Brush("#D4D4D8"));

    private void DrawLines(DrawingContext context, Rect area, string[] lines, Typeface face, double size, double step, IBrush? brush = null)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            Write(context, lines[i], area.TopLeft + new Point(0, i * step * _unit), size, brush ?? Ink, face);
        }
    }

    private void DrawTable(DrawingContext context, Rect area, string[] head, string[][] rows)
    {
        var width = area.Width / head.Length;
        var row = 28 * _unit;
        context.FillRectangle(Bar, area.WithHeight(row), (float)(4 * _unit));
        for (var r = -1; r < rows.Length; r++)
        {
            for (var c = 0; c < head.Length; c++)
            {
                Write(context, r < 0 ? head[c] : rows[r][c], new Point(area.X + (10 * _unit) + (c * width), area.Y + ((r + 1) * row) + (6 * _unit)), 12.5, r < 0 ? Faint : Ink);
            }

            if (r >= 0)
            {
                context.FillRectangle(Bar, new Rect(area.X, area.Y + ((r + 2) * row), area.Width, 1));
            }
        }
    }

    private void Write(DrawingContext context, string text, Point at, double size, IBrush brush, Typeface? face = null) =>
        context.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face ?? Text, size * _unit, brush), at);
}
