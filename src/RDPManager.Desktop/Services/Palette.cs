using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace RDPManager.Desktop.Services;

/// <summary>
/// Colours for connection and folder icons: each hue has one value for dark and one for light surfaces. Brushes are cached,
/// so rows never allocate any.
/// </summary>
public static class Palette
{
    public static IReadOnlyList<PaletteColor> Colors { get; } =
    [
        new("Blue", "#0078D4", "#60A5FA", "#2563EB"),
        new("Cyan", "#0099BC", "#22D3EE", "#0891B2"),
        new("Teal", "#00B7C3", "#2DD4BF", "#0D9488"),
        new("Green", "#107C10", "#4ADE80", "#16A34A"),
        new("Lime", "#6EB22F", "#A3E635", "#65A30D"),
        new("Orange", "#FF8C00", "#FB923C", "#EA580C"),
        new("Red", "#E81123", "#F87171", "#DC2626"),
        new("Magenta", "#E3008C", "#F472B6", "#DB2777"),
        new("Purple", "#8764B8", "#A78BFA", "#7C3AED"),
        new("Indigo", "#6B69D6", "#818CF8", "#4F46E5"),
        new("Slate", "#486860", "#8DB5A9", "#4B6B62"),
        new("Grey", "#9E9E9E", "#A1A1AA", "#71717A"),
    ];

    /// <summary>Colours of older libraries, by their nearest hue.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["#C50F1F"] = "#E81123",
    };

    private static readonly Dictionary<string, IImmutableBrush> Custom = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsDark { get; set; } = true;

    public static PaletteColor? Find(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return null;
        }

        var key = Aliases.TryGetValue(stored, out var alias) ? alias : stored;
        foreach (var color in Colors)
        {
            if (string.Equals(color.Stored, key, StringComparison.OrdinalIgnoreCase))
            {
                return color;
            }
        }

        return null;
    }

    /// <summary>The brush for a stored colour in the current theme; null means "use the neutral icon colour".</summary>
    public static IImmutableBrush? BrushFor(string? stored)
    {
        if (Find(stored) is { } color)
        {
            return IsDark ? color.DarkBrush : color.LightBrush;
        }

        if (stored is null || !Color.TryParse(stored, out var parsed))
        {
            return null;
        }

        lock (Custom)
        {
            if (!Custom.TryGetValue(stored, out var brush))
            {
                brush = new ImmutableSolidColorBrush(parsed);
                Custom[stored] = brush;
            }

            return brush;
        }
    }

    /// <summary>none → first → … → last → none.</summary>
    public static string? Next(string? current)
    {
        var index = -1;
        var found = Find(current);
        for (var i = 0; i < Colors.Count; i++)
        {
            if (ReferenceEquals(Colors[i], found))
            {
                index = i;
                break;
            }
        }

        return index + 1 < Colors.Count ? Colors[index + 1].Stored : null;
    }
}

public sealed class PaletteColor(string name, string stored, string dark, string light)
{
    public string Name { get; } = name;

    public string Stored { get; } = stored;

    public IImmutableBrush DarkBrush { get; } = new ImmutableSolidColorBrush(Color.Parse(dark));

    public IImmutableBrush LightBrush { get; } = new ImmutableSolidColorBrush(Color.Parse(light));

    public IImmutableBrush Brush => Palette.IsDark ? DarkBrush : LightBrush;
}
