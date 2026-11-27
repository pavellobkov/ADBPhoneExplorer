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

    /// <summary>Переводит звёздные ширины колонок в пиксели (см. <see cref="DataGridColumnSizer"/>).</summary>
    private void OnFirstLayoutUpdated(object? sender, EventArgs e)
    {
        LayoutUpdated -= OnFirstLayoutUpdated;
        DataGridColumnSizer.AttachAll(this);
    }

    /// <summary>Двойной клик по папке — переход внутрь.</summary>
    private async void OnEntriesDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is FileBrowserViewModel viewModel && viewModel.SelectedEntry is { IsDirectory: true })
        {
            await viewModel.NavigateAsync(viewModel.SelectedEntry.Path);
        }
    }
}
