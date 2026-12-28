using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace RDPManager.Desktop.Controls;

/// <summary>
/// Lets a style switch ClearType off for icon glyphs: it gives their thin strokes coloured edges. Avalonia offers this only
/// as a method.
/// </summary>
public sealed class IconText
{
    public static readonly AttachedProperty<bool> NeutralEdgesProperty =
        AvaloniaProperty.RegisterAttached<IconText, TextBlock, bool>("NeutralEdges");

    static IconText() => NeutralEdgesProperty.Changed.AddClassHandler<TextBlock>((text, e) =>
        TextOptions.SetTextRenderingMode(text, e.GetNewValue<bool>() ? TextRenderingMode.Antialias : TextRenderingMode.Unspecified));

    private IconText()
    {
    }

    public static bool GetNeutralEdges(TextBlock text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.GetValue(NeutralEdgesProperty);
    }

    public static void SetNeutralEdges(TextBlock text, bool value)
    {
        ArgumentNullException.ThrowIfNull(text);
        text.SetValue(NeutralEdgesProperty, value);
    }
}
