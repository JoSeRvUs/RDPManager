using Avalonia.Interactivity;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.ViewModels;

namespace RDPManager.Desktop.Views;

public partial class FolderEditorWindow : ChromeWindow
{
    public FolderEditorWindow()
    {
        InitializeComponent();
        Opened += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FolderEditorViewModel vm && vm.TryComplete())
        {
            Close(true);
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
