using Avalonia.Automation;
using Avalonia.Interactivity;
using RDPManager.Desktop.Controls;

namespace RDPManager.Desktop.Views;

public partial class TextPromptWindow : ChromeWindow
{
    public TextPromptWindow()
        : this("RDPManager", string.Empty, string.Empty)
    {
    }

    public TextPromptWindow(string title, string message, string placeholder)
    {
        InitializeComponent();
        Title = title;
        HeadingText.Text = title;
        MessageText.Text = message;
        AnswerBox.PlaceholderText = placeholder;
        AutomationProperties.SetName(AnswerBox, placeholder);
        Opened += (_, _) => AnswerBox.Focus();
    }

    public string? Answer { get; private set; }

    private void OnConfirm(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(AnswerBox.Text))
        {
            AnswerBox.Focus();
            return;
        }

        Answer = AnswerBox.Text.Trim();
        Close(true);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
