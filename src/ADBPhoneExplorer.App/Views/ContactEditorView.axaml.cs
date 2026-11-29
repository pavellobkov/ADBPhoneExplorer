using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ADBPhoneExplorer.App.Views;

/// <summary>The contact edit form: used both in a separate window and in the card.</summary>
public partial class ContactEditorView : UserControl
{
    public ContactEditorView()
    {
        InitializeComponent();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
