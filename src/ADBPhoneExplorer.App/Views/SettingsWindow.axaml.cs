using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ADBPhoneExplorer.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ViewModels.SettingsViewModel viewModel)
            {
                viewModel.CloseRequested += (_, saved) => Close(saved);
                Closed += (_, _) => viewModel.Detach();
            }
        };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
