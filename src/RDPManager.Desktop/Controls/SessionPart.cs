using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Controls;

/// <summary>A view of one session that shows how long it has been connected: the time runs while the view is on the screen.</summary>
public class SessionPart : UserControl
{
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };

    public SessionPart() => _clock.Tick += (_, _) => (DataContext as SessionViewModel)?.Tick();

    protected override Type StyleKeyOverride => typeof(UserControl);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as SessionViewModel)?.Tick();
        _clock.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _clock.Stop();
    }
}
