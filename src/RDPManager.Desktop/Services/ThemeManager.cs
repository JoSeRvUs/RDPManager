using Avalonia;
using Avalonia.Styling;
using RDPManager.Core.Connections;

namespace RDPManager.Desktop.Services;

public static class ThemeManager
{
    public static event EventHandler? Changed;

    public static void Initialize(Application app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.ActualThemeVariantChanged += (_, _) => Sync(app);
        Sync(app);
    }

    public static void Apply(AppTheme theme)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = theme switch
            {
                AppTheme.Light => ThemeVariant.Light,
                AppTheme.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
            Sync(app);
        }
    }

    private static void Sync(Application app)
    {
        var dark = app.ActualThemeVariant != ThemeVariant.Light;
        if (dark != Palette.IsDark)
        {
            Palette.IsDark = dark;
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }
}
