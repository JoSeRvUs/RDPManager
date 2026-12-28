using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace RDPManager.Desktop.Controls;

/// <summary>
/// The CyberArk mark in the greys of the other icons, on their 16 px grid. The lighter faces lie on the dark shape, so no
/// background shows through between them.
/// </summary>
public sealed class CyberArkMark : Control
{
    public static readonly StyledProperty<IBrush?> DarkFaceProperty = AvaloniaProperty.Register<CyberArkMark, IBrush?>(nameof(DarkFace));

    public static readonly StyledProperty<IBrush?> LightFaceProperty = AvaloniaProperty.Register<CyberArkMark, IBrush?>(nameof(LightFace));

    public static readonly StyledProperty<IBrush?> InnerFaceProperty = AvaloniaProperty.Register<CyberArkMark, IBrush?>(nameof(InnerFace));

    private const double Grid = 16;

    private static readonly Geometry Outline = StreamGeometry.Parse("M8,0 L15,4 L11.5,6 L11.5,10 L8,8 L4.5,10 L8,12 L15,8 L15,12 L8,16 L1,12 L1,4 Z");
    private static readonly Geometry LightFaces = StreamGeometry.Parse("M8,0 L8,4 L4.5,6 L1,4 Z M1,12 L4.5,10 L8,12 L8,16 Z");
    private static readonly Geometry Inner = StreamGeometry.Parse("M8,4 L11.5,6 L11.5,10 L8,8 Z");

    static CyberArkMark() => AffectsRender<CyberArkMark>(DarkFaceProperty, LightFaceProperty, InnerFaceProperty);

    public CyberArkMark() => (Width, Height) = (Grid, Grid);

    public IBrush? DarkFace
    {
        get => GetValue(DarkFaceProperty);
        set => SetValue(DarkFaceProperty, value);
    }

    public IBrush? LightFace
    {
        get => GetValue(LightFaceProperty);
        set => SetValue(LightFaceProperty, value);
    }

    public IBrush? InnerFace
    {
        get => GetValue(InnerFaceProperty);
        set => SetValue(InnerFaceProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        using var scale = context.PushTransform(Matrix.CreateScale(Bounds.Width / Grid, Bounds.Height / Grid));
        context.DrawGeometry(DarkFace, null, Outline);
        context.DrawGeometry(LightFace, null, LightFaces);
        context.DrawGeometry(InnerFace, null, Inner);
    }
}
