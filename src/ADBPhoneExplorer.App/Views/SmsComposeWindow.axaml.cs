using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

namespace ADBPhoneExplorer.App.Views;

public partial class SmsComposeWindow : Window
{
    public SmsComposeWindow()
    {
        InitializeComponent();

        Opened += (_, _) =>
        {
            // The cursor goes straight to the message text field — that is more convenient.
            var textBoxes = this.GetVisualDescendants().OfType<TextBox>().ToList();
            textBoxes.LastOrDefault()?.Focus();
        };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
