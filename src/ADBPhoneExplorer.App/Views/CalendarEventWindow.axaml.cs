using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using ADBPhoneExplorer.App.ViewModels;

namespace ADBPhoneExplorer.App.Views;

public partial class CalendarEventWindow : Window
{
    public CalendarEventWindow()
    {
        InitializeComponent();

        Opened += async (_, _) =>
        {
            // Курсор сразу в названии события — так удобнее вводить с клавиатуры.
            this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus();

            if (DataContext is CalendarEventViewModel viewModel)
            {
                viewModel.CloseRequested += (_, _) => Close();
                await viewModel.LoadAsync();
            }
        };
    }

    /// <summary>Открывает окно и сообщает, было ли событие добавлено.</summary>
    public static async Task<bool> ShowAsync(Window owner, CalendarEventViewModel viewModel)
    {
        var window = new CalendarEventWindow { DataContext = viewModel };
        await window.ShowDialog(owner);
        return viewModel.Saved;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
