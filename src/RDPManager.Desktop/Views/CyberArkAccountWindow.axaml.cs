using Avalonia.Interactivity;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Views;

/// <summary>The CyberArk account for the user's servers. Closed without an answer, it asks again after the next sign-in.</summary>
public partial class CyberArkAccountWindow : ChromeWindow
{
    public CyberArkAccountWindow()
    {
        InitializeComponent();
        Opened += (_, _) => AccountBox.Focus();
    }

    private CyberArkAccountPromptViewModel? ViewModel => DataContext as CyberArkAccountPromptViewModel;

    private void OnPrimary(object? sender, RoutedEventArgs e)
    {
        if (ViewModel?.TryComplete() == true)
        {
            Close(true);
        }
    }

    private void OnDirectly(object? sender, RoutedEventArgs e)
    {
        ViewModel?.ConnectDirectly();
        Close(true);
    }
}
