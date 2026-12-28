using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>
/// The windows are made of the same parts (UI-UX.md, "Type and size"): sizes of text and colours come from the styles in
/// App.axaml, distances are steps of 4 px, and dialogs share one width and one label column.
/// </summary>
public sealed partial class ConsistencyTests
{
    private const int Step = 4;
    private const int WindowFrame = 6; // between the edge of a window, its panels and its sessions

    private static readonly string Source = Path.GetFullPath(Path.Combine(SourceDirectory(), "../../src/RDPManager.Desktop"));

    // The theme previews in Settings are small pictures of the app, with their own sizes and colours.
    private static readonly IEnumerable<(string File, string Line)> Markup =
        Directory.EnumerateFiles(Path.Combine(Source, "Views"), "*.axaml")
            .SelectMany(file => File.ReadLines(file).Select(line => (Path.GetFileName(file), line.Trim())))
            .Where(l => !Preview().IsMatch(l.Item2))
            .ToList();

    [Fact]
    public void SizesOfText_AreInTheStyles() => Assert.DoesNotContain(Markup, l => l.Line.Contains("FontSize=\"", StringComparison.Ordinal));

    [Fact]
    public void Distances_AreOnTheGrid() =>
        Assert.Empty(Markup.SelectMany(l => Distance().Matches(l.Line).Where(m => !m.Groups[1].Value.Split(',').All(IsOnTheGrid)).Select(m => $"{l.File}: {m.Value}")));

    [Fact]
    public void Dialogs_HaveOneWidth_AndOneLabelColumn()
    {
        var dialogs = Directory.EnumerateFiles(Path.Combine(Source, "Views"), "*.axaml").Select(File.ReadAllText)
            .Where(text => text.Contains("SizeToContent=\"Height\"", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(dialogs);
        Assert.All(dialogs, text => Assert.Contains("Width=\"480\" SizeToContent=\"Height\"", text, StringComparison.Ordinal));
        Assert.All(dialogs.SelectMany(text => LabelColumn().Matches(text)), m => Assert.Equal("112", m.Groups[1].Value));
    }

    private static bool IsOnTheGrid(string value)
    {
        var size = Math.Abs(double.Parse(value, CultureInfo.InvariantCulture));
        return size % Step == 0 || size == WindowFrame;
    }

    private static string SourceDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    [GeneratedRegex("#[0-9A-Fa-f]{6}\"")]
    private static partial Regex Preview();

    [GeneratedRegex("""(?<!\w)(?:Spacing|Margin|Padding)="([-0-9.,]+)["]""")]
    private static partial Regex Distance();

    [GeneratedRegex("""Classes="field" ColumnDefinitions="(\d+),""")]
    private static partial Regex LabelColumn();
}
