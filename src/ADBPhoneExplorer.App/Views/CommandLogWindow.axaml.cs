using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace ADBPhoneExplorer.App.Views;

public partial class CommandLogWindow : Window
{
    public CommandLogWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ViewModels.CommandLogViewModel viewModel)
            {
                viewModel.CopyRequested += async (_, text) =>
                {
                    var clipboard = Clipboard;
                    if (clipboard is not null)
                    {
                        await clipboard.SetTextAsync(text);
                    }
                };
            }
        };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
