using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace RDPManager.Desktop.Controls;

/// <summary>The first line of every panel under the title bar: status light, name, and one detail at the right.</summary>
public sealed class PanelHeader : Grid
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<PanelHeader, string?>(nameof(Title));
    public static readonly StyledProperty<string?> DetailProperty = AvaloniaProperty.Register<PanelHeader, string?>(nameof(Detail));
    public static readonly StyledProperty<bool> HasLightProperty = AvaloniaProperty.Register<PanelHeader, bool>(nameof(HasLight), true);
    public static readonly StyledProperty<bool> IsBusyProperty = AvaloniaProperty.Register<PanelHeader, bool>(nameof(IsBusy));
    public static readonly StyledProperty<bool> IsReadyProperty = AvaloniaProperty.Register<PanelHeader, bool>(nameof(IsReady));
    public static readonly StyledProperty<bool> IsFailedProperty = AvaloniaProperty.Register<PanelHeader, bool>(nameof(IsFailed));

    private readonly Border _light = new() { Classes = { "led" }, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _title = new() { Classes = { "panelTitle" } };
    private readonly TextBlock _detail = new() { Classes = { "caption" }, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    public PanelHeader()
    {
        ColumnDefinitions = new ColumnDefinitions("Auto,*,12,Auto") { [3] = { MaxWidth = 204 } };
        SetColumn(_title, 1);
        SetColumn(_detail, 3);
        Children.Add(_light);
        Children.Add(_title);
        Children.Add(_detail);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Detail
    {
        get => GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    public bool HasLight
    {
        get => GetValue(HasLightProperty);
        set => SetValue(HasLightProperty, value);
    }

    public bool IsBusy
    {
        get => GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    public bool IsReady
    {
        get => GetValue(IsReadyProperty);
        set => SetValue(IsReadyProperty, value);
    }

    public bool IsFailed
    {
        get => GetValue(IsFailedProperty);
        set => SetValue(IsFailedProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty)
        {
            _title.Text = Title;
        }
        else if (change.Property == DetailProperty)
        {
            _detail.Text = Detail;
            ToolTip.SetTip(_detail, Detail);
        }
        else if (change.Property == HasLightProperty)
        {
            _light.IsVisible = HasLight;
        }
        else if (change.Property == IsBusyProperty)
        {
            _light.Classes.Set("connecting", IsBusy);
        }
        else if (change.Property == IsReadyProperty)
        {
            _light.Classes.Set("connected", IsReady);
        }
        else if (change.Property == IsFailedProperty)
        {
            _light.Classes.Set("failed", IsFailed);
        }
    }
}
