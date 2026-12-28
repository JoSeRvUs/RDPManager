using Avalonia.Interactivity;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Views;

public partial class ConnectionEditorWindow : ChromeWindow
{
    public ConnectionEditorWindow()
    {
        InitializeComponent();
        Opened += (_, _) =>
        {
            if (DataContext is ConnectionEditorViewModel { Host.Length: > 0 })
            {
                NameBox.Focus();
                NameBox.SelectAll();
            }
            else
            {
                HostBox.Focus();
            }
        };
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ConnectionEditorViewModel vm && vm.TryComplete())
        {
            Close(true);
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
