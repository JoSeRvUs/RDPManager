using Avalonia.Media;
using RDPManager.Core.Connections;

namespace RDPManager.Desktop.Services;

/// <summary>
/// Glyphs of the bundled Fluent System Icons font (ic_fluent_*_20_regular). XAML uses the same codepoints as entities.
/// </summary>
public static class Icons
{
    /// <summary>Outline → filled glyph. The two fonts have different codepoints (ic_fluent_*_20_filled).</summary>
    private static readonly Dictionary<string, string> FilledGlyphs = new Dictionary<int, int>
    {
        [0xF6A9] = 0xF6B2, [0xF418] = 0xF41C, [0xF70F] = 0xF718, [0xF359] = 0xF359, [0xF45A] = 0xF45E, [0xF6BE] = 0xF6C7,
        [0xF4C3] = 0xF4CD, [0xE499] = 0xE4A5, [0xF2E4] = 0xF2E4, [0xF5BD] = 0xF5C7, [0xE618] = 0xE625, [0xF2EF] = 0xF2EF,
        [0xE999] = 0xE9AB, [0xF133] = 0xF133, [0xE387] = 0xE39C, [0xF77C] = 0xF794, [0xF480] = 0xF487, [0xE78F] = 0xE79D,
        [0xE466] = 0xE472, [0xE20B] = 0xE21F,
    }.ToDictionary(p => G(p.Key), p => G(p.Value), StringComparer.Ordinal);

    public static readonly string Settings = G(0xF6A9);
    public static readonly string Folder = G(0xF418);
    public static readonly string Star = G(0xF70F);
    public static readonly string Enter = G(0xE0BF);
    public static readonly string Desktop = G(0xF359);
    public static readonly string Globe = G(0xF45A);
    public static readonly string Shield = G(0xF6BE);

    public static string For(ConnectionIcon icon) => icon switch
    {
        ConnectionIcon.Laptop => G(0xF4C3),
        ConnectionIcon.DesktopMac => G(0xE499),
        ConnectionIcon.Cloud => G(0xF2E4),
        ConnectionIcon.Globe => Globe,
        ConnectionIcon.Person => G(0xF5BD),
        ConnectionIcon.Folder => Folder,
        ConnectionIcon.Settings => Settings,
        ConnectionIcon.Flash => G(0xE618),
        ConnectionIcon.Code => G(0xF2EF),
        ConnectionIcon.Star => Star,
        ConnectionIcon.PlugConnected => G(0xE999),
        ConnectionIcon.Apps => G(0xF133),
        ConnectionIcon.CloudArchive => G(0xE387),
        ConnectionIcon.Tag => G(0xF77C),
        ConnectionIcon.Home => G(0xF480),
        ConnectionIcon.Shield => Shield,
        ConnectionIcon.Lock => G(0xE78F),
        ConnectionIcon.Database => G(0xE466),
        ConnectionIcon.Building => G(0xE20B),
        _ => Desktop,
    };

    /// <summary>The filled variant, for icons with a colour (class "icon filled"): an outline is too thin to carry one.</summary>
    public static string Filled(string glyph) => FilledGlyphs.GetValueOrDefault(glyph, string.Empty);

    public static IImmutableBrush? BrushFor(string? hex) => Palette.BrushFor(hex);

    private static string G(int codepoint) => char.ConvertFromUtf32(codepoint);
}
