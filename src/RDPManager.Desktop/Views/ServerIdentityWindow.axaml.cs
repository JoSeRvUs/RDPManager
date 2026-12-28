using Avalonia.Interactivity;
using RDPManager.Desktop.Controls;

namespace RDPManager.Desktop.Views;

public partial class ServerIdentityWindow : ChromeWindow
{
    public ServerIdentityWindow() => InitializeComponent();

    private void OnConnect(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
