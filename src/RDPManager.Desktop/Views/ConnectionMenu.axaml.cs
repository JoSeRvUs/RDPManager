using Avalonia.Controls;

namespace RDPManager.Desktop.Views;

public sealed partial class ConnectionMenu : ContextMenu
{
    private readonly bool _isForResult;

    public ConnectionMenu() => InitializeComponent();

    /// <summary>For a search result: without what changes the tree, but with the way to its place there.</summary>
    public bool IsForResult
    {
        get => _isForResult;
        init
        {
            _isForResult = value;
            if (value)
            {
                foreach (var item in Items.OfType<Control>().Where(i => i.Classes.Contains("tree")).ToList())
                {
                    Items.Remove(item);
                }

                ShowInTree.IsVisible = true;
            }
        }
    }

    protected override Type StyleKeyOverride => typeof(ContextMenu);
}
