using Avalonia.Interactivity;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Views;

public partial class CredentialPromptWindow : ChromeWindow
{
    public CredentialPromptWindow()
    {
        InitializeComponent();
        Opened += (_, _) =>
        {
            if (string.IsNullOrEmpty(UserNameBox.Text))
            {
                UserNameBox.Focus();
            }
            else
            {
                PasswordBox.Focus();
            }
        };
    }

    private void OnConnect(object? sender, RoutedEventArgs e)
    {
        if (DataContext is CredentialPromptViewModel vm && vm.TryComplete())
        {
            Close(true);
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
