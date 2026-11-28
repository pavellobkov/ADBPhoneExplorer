using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using ADBPhoneExplorer.App.ViewModels;

namespace ADBPhoneExplorer.App.Views;

public partial class FileBrowserWindow : Window
{
    public FileBrowserWindow()
    {
        InitializeComponent();
        Opened += async (_, _) =>
        {
            LayoutUpdated += OnFirstLayoutUpdated;

            if (DataContext is FileBrowserViewModel viewModel)
            {
                viewModel.CloseRequested += (_, _) => Close();
                await viewModel.LoadAsync();
            }
        };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    /// <summary>Converts the star column widths to pixels (see <see cref="DataGridColumnSizer"/>).</summary>
    private void OnFirstLayoutUpdated(object? sender, EventArgs e)
    {
        LayoutUpdated -= OnFirstLayoutUpdated;
        DataGridColumnSizer.AttachAll(this);
    }

    /// <summary>Double-clicking a folder navigates inside it.</summary>
    private async void OnEntriesDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is FileBrowserViewModel viewModel && viewModel.SelectedEntry is { IsDirectory: true })
        {
            await viewModel.NavigateAsync(viewModel.SelectedEntry.Path);
        }
    }
}
