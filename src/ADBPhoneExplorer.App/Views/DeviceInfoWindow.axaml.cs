using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace ADBPhoneExplorer.App.Views;

public partial class DeviceInfoWindow : Window
{
    public DeviceInfoWindow()
    {
        InitializeComponent();
        Opened += async (_, _) =>
        {
            if (DataContext is ViewModels.DeviceInfoViewModel viewModel)
            {
                await viewModel.LoadAsync();
            }
        };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    /// <summary>Copies all "property: value" rows to the clipboard.</summary>
    private async void OnCopyAll(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.DeviceInfoViewModel viewModel)
        {
            return;
        }

        var text = string.Join(Environment.NewLine,
            viewModel.Rows.Select(row => row.Name + ": " + row.Value));

        var clipboard = Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(text);
        }
    }
}
