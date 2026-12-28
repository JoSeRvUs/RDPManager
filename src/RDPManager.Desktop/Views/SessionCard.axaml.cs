using Avalonia;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Views;

/// <summary>The technical side of a session, as the tooltip of its tab and of its name.</summary>
public partial class SessionCard : SessionPart
{
    public SessionCard() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (DataContext is SessionViewModel session)
        {
            _ = session.CheckPortAsync();
        }
    }
}
