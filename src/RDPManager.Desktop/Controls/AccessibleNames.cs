using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace RDPManager.Desktop.Controls;

/// <summary>
/// Names for screen readers, taken from what is on the screen: a field from the label in its row, a list row from its text.
/// </summary>
internal static class AccessibleNames
{
    static AccessibleNames()
    {
        Control.LoadedEvent.AddClassHandler<Grid>((grid, _) =>
        {
            if (grid.Classes.Contains("field") && grid.Children.OfType<TextBlock>().FirstOrDefault(t => t.Classes.Contains("label")) is { } label)
            {
                foreach (var field in grid.Children.Where(c => c != label && c.Focusable))
                {
                    AutomationProperties.SetLabeledBy(field, label);
                }
            }
        });
        Control.LoadedEvent.AddClassHandler<ListBoxItem>((item, _) =>
        {
            if (item.Content is Control content && content.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => !t.Classes.Contains("icon")) is { } text)
            {
                AutomationProperties.SetLabeledBy(item, text);
            }
        });
    }

    public static void Install()
    {
    }
}
