using Avalonia.Controls;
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
