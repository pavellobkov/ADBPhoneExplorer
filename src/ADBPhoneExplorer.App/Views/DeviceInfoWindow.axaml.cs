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
}
