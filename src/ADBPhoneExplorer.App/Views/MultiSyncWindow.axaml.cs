using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ADBPhoneExplorer.App.Views;

public partial class MultiSyncWindow : Window
{
    public MultiSyncWindow()
    {
        InitializeComponent();
        LayoutUpdated += OnFirstLayoutUpdated;
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ViewModels.MultiSyncViewModel viewModel)
            {
                viewModel.CloseRequested += (_, _) => Close();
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
}
