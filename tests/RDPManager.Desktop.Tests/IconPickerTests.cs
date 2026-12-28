using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDPManager.Core.Connections;
using RDPManager.Desktop.ViewModels;
using RDPManager.Desktop.Views;
using Xunit;

namespace RDPManager.Desktop.Tests;

public sealed class IconPickerTests
{
    [AvaloniaFact]
    public void ShowsTheSavedIconAndColour_AndOneClickChangesThem()
    {
        var entry = TestContext.SampleLibrary().Connections[0] with { Icon = ConnectionIcon.Database, IconColor = "#E81123" };
        var viewModel = new ConnectionEditorViewModel(LibraryData.Empty, ConnectionSettings.SecureDefaults, entry, null);
        var window = new ConnectionEditorWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ConnectionIcon.Database, viewModel.SelectedIcon?.Icon);
        Assert.Equal("Red", viewModel.SelectedIconColor?.Name);

        Click(window, viewModel.IconOptions.Single(i => i.Icon == ConnectionIcon.Cloud));
        Click(window, viewModel.ColorOptions.Single(c => c.Name == "Green"));
        Assert.True(viewModel.TryComplete());
        Assert.Equal(ConnectionIcon.Cloud, viewModel.Result!.Icon);
        Assert.Equal("#107C10", viewModel.Result.IconColor);

        Click(window, viewModel.ColorOptions[0]);
        Assert.True(viewModel.TryComplete());
        Assert.Null(viewModel.Result.IconColor);
        window.Close();
    }

    private static void Click(Window window, object option)
    {
        var tile = window.GetVisualDescendants().OfType<ListBoxItem>().Single(i => i.DataContext == option);
        var point = tile.TranslatePoint(new(tile.Bounds.Width / 2, tile.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
