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
            // The cursor goes straight to the event title — that is more convenient for keyboard input.
            this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus();

            if (DataContext is CalendarEventViewModel viewModel)
            {
                viewModel.CloseRequested += (_, _) => Close();
                await viewModel.LoadAsync();
            }
        };
    }

    /// <summary>Opens the window and reports whether the event was added.</summary>
    public static async Task<bool> ShowAsync(Window owner, CalendarEventViewModel viewModel)
    {
        var window = new CalendarEventWindow { DataContext = viewModel };
        await window.ShowDialog(owner);
        return viewModel.Saved;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
