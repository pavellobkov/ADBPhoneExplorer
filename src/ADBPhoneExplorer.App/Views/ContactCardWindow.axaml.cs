using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.App.ViewModels;

namespace ADBPhoneExplorer.App.Views;

public partial class ContactCardWindow : Window
{
    public ContactCardWindow()
    {
        InitializeComponent();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    /// <summary>Esc cancels the inline editing (if any) or closes the card.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;

            if (DataContext is ContactCardViewModel { IsEditing: true } editing)
            {
                editing.CancelEditCommand.Execute(null);
                return;
            }

            Close();
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (DataContext is ContactCardViewModel viewModel)
        {
            viewModel.CopyRequested += async (_, text) =>
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                var clipboard = Clipboard;
                if (clipboard is not null)
                {
                    await clipboard.SetTextAsync(text);
                    viewModel.StatusText = Loc.T("Скопировано в буфер обмена");
                }
            };
        }
    }
}
