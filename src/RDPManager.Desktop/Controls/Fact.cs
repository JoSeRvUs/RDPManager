using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace RDPManager.Desktop.Controls;

/// <summary>One line of a session's card: what it is, and its value. Not there at all without a value.</summary>
public sealed class Fact : Grid
{
    public static readonly StyledProperty<string?> ValueProperty = AvaloniaProperty.Register<Fact, string?>(nameof(Value));

    private readonly TextBlock _label = new() { Classes = { "caption" }, Padding = new Thickness(0, 1, 0, 0) }; // on one line with the larger value
    private readonly TextBlock _value = new() { TextWrapping = TextWrapping.Wrap, MaxLines = 4, TextTrimming = TextTrimming.CharacterEllipsis };

    public Fact()
    {
        ColumnDefinitions = new ColumnDefinitions("76,12,*");
        SetColumn(_value, 2);
        Children.Add(_label);
        Children.Add(_value);
        IsVisible = false;
    }

    public string? Label
    {
        get => _label.Text;
        set => _label.Text = value;
    }

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty)
        {
            _value.Text = Value;
            IsVisible = !string.IsNullOrEmpty(Value);
        }
    }
}
