using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ADBPhoneExplorer.App.Views;

/// <summary>Форма редактирования контакта: используется и в отдельном окне, и в карточке.</summary>
public partial class ContactEditorView : UserControl
{
    public ContactEditorView()
    {
        InitializeComponent();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
