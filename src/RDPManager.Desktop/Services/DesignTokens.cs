using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;

namespace RDPManager.Desktop.Services;

/// <summary>
/// Every colour of the app, dark and light. Neutral except for the status tokens (<see cref="IsStatus"/>). The Fluent control
/// keys are mapped onto the tokens, so a theme switch updates every control.
/// </summary>
public static class DesignTokens
{
    /// <summary>Token → (dark, light). Colours with alpha are #AARRGGBB.</summary>
    private static readonly (string Key, string Dark, string Light)[] Brushes =
    [
        ("FrameBrush", "#18181A", "#F0F0F2"),
        ("CardBrush", "#222225", "#FFFFFF"),
        // Side by side: the thin edge of the active session. The others have none.
        ("ActiveSessionBrush", "#85858D", "#8E8E96"),
        // Tabs on the window's frame: resting, under the pointer, selected.
        ("TabBrush", "#222225", "#E5E5EA"),
        ("TabHoverBrush", "#2D2D31", "#DADAE0"),
        ("TabSelectedBrush", "#3D3D43", "#FFFFFF"),
        ("HoverBrush", "#12FFFFFF", "#0A000000"),
        ("PressedBrush", "#0CFFFFFF", "#07000000"),
        ("SelectedBrush", "#24FFFFFF", "#16000000"),
        ("LineBrush", "#323236", "#E6E6EA"),
        ("GuideBrush", "#46464C", "#CCCCD3"),
        ("FieldBrush", "#2D2D31", "#F1F1F4"),
        ("FieldStrokeBrush", "#2D2D31", "#F1F1F4"),
        ("FieldBottomBrush", "#424248", "#D9D9DF"),
        ("ButtonBrush", "#323237", "#E3E3E8"),
        ("ButtonHoverBrush", "#3D3D43", "#D7D7DD"),
        ("FlyoutBrush", "#28282C", "#FFFFFF"),
        ("FlyoutStrokeBrush", "#37373C", "#E0E0E5"),
        ("TextBrush", "#F4F4F5", "#18181B"),
        ("Text2Brush", "#D4D4D8", "#3F3F46"),
        ("Text3Brush", "#A6A6AE", "#62626B"),
        // Emphasis: primary button, checked controls. White on dark, near-black on light.
        ("AccentBrush", "#F4F4F5", "#18181B"),
        ("AccentHoverBrush", "#D9D9DE", "#3F3F46"),
        ("OnAccentBrush", "#18181B", "#FFFFFF"),
        ("TextSelectionBrush", "#5A5A62", "#CFCFD6"),
        ("MarkDarkBrush", "#76767C", "#5E5E62"),
        ("MarkLightBrush", "#9A9AA0", "#7C7C80"),
        ("MarkInnerBrush", "#C4C4CA", "#A4A4A9"),

        // Status, the only colours: green = connected/safe, yellow = in progress/attention, red = failed/destructive.
        ("LedOnBrush", "#4ADE80", "#16A34A"),
        ("LedWaitBrush", "#FBBF24", "#D97706"),
        ("LedErrorBrush", "#F87171", "#DC2626"),
        ("LedIdleBrush", "#71717A", "#A1A1AA"),
        ("BannerBrush", "#3A3018", "#FEF3C7"),
        ("BannerTextBrush", "#FDE68A", "#713F12"),
        ("ErrorTextBrush", "#FCA5A5", "#B91C1C"),
        ("ErrorSurfaceBrush", "#3B2427", "#FEECEC"),
        ("DangerBrush", "#DC2626", "#DC2626"),
        ("DangerHoverBrush", "#C81E1E", "#B91C1C"),
        ("OnDangerBrush", "#FFFFFF", "#FFFFFF"),
    ];

    private static readonly (string Key, string Dark, string Light)[] Shadows =
    [
        ("LedOnHalo", "0 0 0 2 #304ADE80", "0 0 0 2 #2616A34A"),
        ("LedWaitHalo", "0 0 0 2 #30FBBF24", "0 0 0 2 #26D97706"),
        ("LedErrorHalo", "0 0 0 2 #30F87171", "0 0 0 2 #26DC2626"),
    ];

    /// <summary>Fluent control resource → token.</summary>
    private static readonly (string FluentKey, string Token)[] FluentAliases =
    [
        ("TextControlBackground", "FieldBrush"),
        ("TextControlBackgroundPointerOver", "FieldBrush"),
        ("TextControlBackgroundFocused", "FieldBrush"),
        ("TextControlBorderBrush", "FieldStrokeBrush"),
        ("TextControlBorderBrushPointerOver", "FieldBottomBrush"),
        ("TextControlBorderBrushFocused", "Text3Brush"),
        ("TextControlForeground", "TextBrush"),
        ("TextControlForegroundPointerOver", "TextBrush"),
        ("TextControlForegroundFocused", "TextBrush"),
        ("TextControlPlaceholderForeground", "Text3Brush"),
        ("TextControlPlaceholderForegroundPointerOver", "Text3Brush"),
        ("TextControlPlaceholderForegroundFocused", "Text3Brush"),
        ("TextControlButtonForeground", "Text2Brush"),
        ("TextControlButtonForegroundPointerOver", "TextBrush"),
        ("TextControlButtonForegroundPressed", "TextBrush"),
        ("TextControlButtonBackgroundPressed", "PressedBrush"),
        ("ComboBoxBackground", "FieldBrush"),
        ("ComboBoxBackgroundPointerOver", "FieldBrush"),
        ("ComboBoxBackgroundPressed", "FieldBrush"),
        ("ComboBoxBackgroundFocused", "FieldBrush"),
        ("ComboBoxBackgroundUnfocused", "FieldBrush"),
        ("ComboBoxBorderBrush", "FieldStrokeBrush"),
        ("ComboBoxBorderBrushPointerOver", "FieldBottomBrush"),
        ("ComboBoxBorderBrushPressed", "FieldBottomBrush"),
        ("ComboBoxForeground", "TextBrush"),
        ("ComboBoxForegroundFocused", "TextBrush"),
        ("ComboBoxDropDownGlyphForeground", "Text3Brush"),
        ("ComboBoxDropDownBackground", "FlyoutBrush"),
        ("ComboBoxDropDownBorderBrush", "FlyoutStrokeBrush"),
        ("ComboBoxItemBackgroundPointerOver", "HoverBrush"),
        ("ComboBoxItemBackgroundPressed", "SelectedBrush"),
        ("ComboBoxItemBackgroundSelected", "SelectedBrush"),
        ("ComboBoxItemBackgroundSelectedPointerOver", "SelectedBrush"),
        ("ComboBoxItemForeground", "TextBrush"),
        ("ComboBoxItemForegroundSelected", "TextBrush"),
        ("FlyoutPresenterBackground", "FlyoutBrush"),
        ("FlyoutBorderThemeBrush", "FlyoutStrokeBrush"),
        ("MenuFlyoutPresenterBackground", "FlyoutBrush"),
        ("MenuFlyoutPresenterBorderBrush", "FlyoutStrokeBrush"),
        ("MenuFlyoutItemBackgroundPointerOver", "HoverBrush"),
        ("MenuFlyoutItemBackgroundPressed", "SelectedBrush"),
        ("MenuFlyoutItemForeground", "TextBrush"),
        ("MenuFlyoutItemForegroundPointerOver", "TextBrush"),
        ("MenuFlyoutItemKeyboardAcceleratorTextForeground", "Text3Brush"),
        ("ToolTipBackground", "FlyoutBrush"),
        ("ToolTipBorderBrush", "FlyoutStrokeBrush"),
        ("ToolTipForeground", "TextBrush"),
        ("ToggleSwitchFillOn", "AccentBrush"),
        ("ToggleSwitchFillOnPointerOver", "AccentHoverBrush"),
        ("ToggleSwitchFillOnPressed", "AccentBrush"),
        ("ToggleSwitchKnobFillOn", "OnAccentBrush"),
        ("ToggleSwitchKnobFillOnPointerOver", "OnAccentBrush"),
        ("ToggleSwitchKnobFillOnPressed", "OnAccentBrush"),
        ("ToggleSwitchStrokeOff", "Text2Brush"),
        ("ToggleSwitchStrokeOffPointerOver", "TextBrush"),
        ("ToggleSwitchKnobFillOff", "Text2Brush"),
        ("ToggleSwitchKnobFillOffPointerOver", "TextBrush"),
        ("CheckBoxCheckBackgroundFillChecked", "AccentBrush"),
        ("CheckBoxCheckBackgroundFillCheckedPointerOver", "AccentHoverBrush"),
        ("CheckBoxCheckBackgroundFillCheckedPressed", "AccentHoverBrush"),
        ("CheckBoxCheckBackgroundStrokeCheckedPointerOver", "AccentHoverBrush"),
        ("CheckBoxCheckBackgroundStrokeCheckedPressed", "AccentHoverBrush"),
        ("CheckBoxCheckGlyphForegroundChecked", "OnAccentBrush"),
        ("CheckBoxCheckGlyphForegroundCheckedPointerOver", "OnAccentBrush"),
        ("CheckBoxCheckGlyphForegroundCheckedPressed", "OnAccentBrush"),
        ("ToggleButtonBackgroundPointerOver", "HoverBrush"),
        ("ToggleButtonBackgroundPressed", "PressedBrush"),
        ("ToggleButtonBackgroundChecked", "SelectedBrush"),
        ("ToggleButtonBackgroundCheckedPointerOver", "SelectedBrush"),
        ("ToggleButtonBackgroundCheckedPressed", "PressedBrush"),
        ("ToggleButtonForegroundChecked", "TextBrush"),
        ("ToggleButtonForegroundCheckedPointerOver", "TextBrush"),
        ("ToggleButtonForegroundCheckedPressed", "TextBrush"),
        ("ScrollBarThumbFill", "Text3Brush"),
        ("ScrollBarThumbFillPointerOver", "Text2Brush"),
    ];

    /// <summary>Fluent accent colours; without these Fluent takes the Windows accent colour (blue by default).</summary>
    private static readonly string[] AccentColorKeys =
    [
        "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3",
        "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3",
    ];

    public static bool IsStatus(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.StartsWith("Led", StringComparison.Ordinal) || key.StartsWith("Banner", StringComparison.Ordinal)
            || key.StartsWith("Error", StringComparison.Ordinal) || key.StartsWith("Danger", StringComparison.Ordinal);
    }

    public static void Install(IResourceDictionary resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        resources.ThemeDictionaries[ThemeVariant.Dark] = Build(dark: true);
        resources.ThemeDictionaries[ThemeVariant.Light] = Build(dark: false);
    }

    private static ResourceDictionary Build(bool dark)
    {
        var dictionary = new ResourceDictionary();
        var brushes = new Dictionary<string, IImmutableBrush>(StringComparer.Ordinal);
        foreach (var (key, darkValue, lightValue) in Brushes)
        {
            var brush = new ImmutableSolidColorBrush(Color.Parse(dark ? darkValue : lightValue));
            brushes[key] = brush;
            dictionary[key] = brush;
        }

        foreach (var (key, darkValue, lightValue) in Shadows)
        {
            dictionary[key] = BoxShadows.Parse(dark ? darkValue : lightValue);
        }

        foreach (var (fluentKey, token) in FluentAliases)
        {
            dictionary[fluentKey] = brushes[token];
        }

        var accent = ((ImmutableSolidColorBrush)brushes["AccentBrush"]).Color;
        foreach (var key in AccentColorKeys)
        {
            dictionary[key] = accent;
        }

        return dictionary;
    }
}
