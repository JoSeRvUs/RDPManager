using Avalonia.Interactivity;
using Avalonia.Threading;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Views;

public partial class CyberArkSignInWindow : ChromeWindow
{
    private bool _done;

    public CyberArkSignInWindow()
    {
        InitializeComponent();
        Opened += (_, _) =>
        {
            if (DataContext is CyberArkSignInViewModel { CanEditTenant: true } vm && string.IsNullOrWhiteSpace(vm.Tenant))
            {
                TenantBox.Focus();
            }
            else
            {
                UserNameBox.Focus();
            }
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is CyberArkSignInViewModel vm)
        {
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(CyberArkSignInViewModel.IsPin) && vm.IsPin)
                {
                    Dispatcher.UIThread.Post(() => PinBox.Focus());
                }
            };
        }
    }

    protected override void OnClosing(Avalonia.Controls.WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (!_done && DataContext is CyberArkSignInViewModel vm)
        {
            vm.Cancel(); // closed with the title bar while the browser was open
        }
    }

    private async void OnPrimary(object? sender, RoutedEventArgs e)
    {
        if (DataContext is CyberArkSignInViewModel vm && await vm.SignInAsync())
        {
            _done = true;
            Activate(); // back from the browser
            Close(true);
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e)
    {
        if (DataContext is CyberArkSignInViewModel vm)
        {
            vm.Cancel();
        }

        Close(false);
    }
}
