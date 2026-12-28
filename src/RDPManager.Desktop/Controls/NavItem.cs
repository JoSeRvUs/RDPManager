using Avalonia.Controls;

namespace RDPManager.Desktop.Controls;

public sealed class NavItem : ListBoxItem
{
    private readonly TextBlock _icon = new() { Classes = { "icon" } };
    private readonly TextBlock _text = new() { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };

    private Control? _drawn;

    public NavItem()
    {
        Grid.SetColumn(_icon, 1);
        Grid.SetColumn(_text, 3);
        Content = new Grid { ColumnDefinitions = new ColumnDefinitions("8,16,8,*"), Children = { _icon, _text } };
    }

    public string? Glyph
    {
        get => _icon.Text;
        set => _icon.Text = value;
    }

    public Control? Icon
    {
        get => _drawn;
        set
        {
            var row = (Grid)Content!;
            if (_drawn is not null)
            {
                row.Children.Remove(_drawn);
            }

            if ((_drawn = value) is not null)
            {
                Grid.SetColumn(_drawn, 1);
                row.Children.Add(_drawn);
            }
        }
    }

    public string? Text
    {
        get => _text.Text;
        set => _text.Text = value;
    }

    protected override Type StyleKeyOverride => typeof(ListBoxItem);
}
