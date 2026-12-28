using Avalonia;
using Avalonia.Controls;

namespace RDPManager.Desktop.Views;

public enum OverridesSection
{
    Devices = 0,
    Display = 1,
    Gateway = 2,
    Security = 3,
    CyberArk = 4,
}

public partial class SettingsOverridesView : UserControl
{
    public static readonly StyledProperty<OverridesSection> SectionProperty =
        AvaloniaProperty.Register<SettingsOverridesView, OverridesSection>(nameof(Section));

    public SettingsOverridesView()
    {
        InitializeComponent();
        ApplySection();
    }

    public OverridesSection Section
    {
        get => GetValue(SectionProperty);
        set => SetValue(SectionProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SectionProperty)
        {
            ApplySection();
        }
    }

    private void ApplySection()
    {
        DevicesPanel.IsVisible = Section == OverridesSection.Devices;
        DisplayPanel.IsVisible = Section == OverridesSection.Display;
        GatewayPanel.IsVisible = Section == OverridesSection.Gateway;
        SecurityPanel.IsVisible = Section == OverridesSection.Security;
        CyberArkPanel.IsVisible = Section == OverridesSection.CyberArk;
    }
}
