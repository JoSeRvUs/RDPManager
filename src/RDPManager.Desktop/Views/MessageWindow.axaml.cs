using Avalonia.Interactivity;
using RDPManager.Desktop.Controls;

namespace RDPManager.Desktop.Views;

public partial class MessageWindow : ChromeWindow
{
    public MessageWindow()
        : this("RDPManager", string.Empty, "OK", showCancel: false)
    {
    }

    public MessageWindow(string title, string message, string confirmText, bool showCancel, bool destructive = false)
    {
        InitializeComponent();
        Title = title;
        Layout.Title = "RDPManager";
        HeadingText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        ConfirmButton.Classes.Set("accent", !destructive);
        ConfirmButton.Classes.Set("danger", destructive);
        CancelButton.IsVisible = showCancel;
    }

    private void OnConfirm(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
