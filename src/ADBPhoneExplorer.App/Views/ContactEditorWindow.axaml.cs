using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using ADBPhoneExplorer.App.ViewModels;

namespace ADBPhoneExplorer.App.Views;

public partial class ContactEditorWindow : Window
{
    private bool _saved;

    public ContactEditorWindow()
    {
        InitializeComponent();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    /// <summary>Esc closes the editor without saving.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(false);
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (DataContext is ContactEditorViewModel viewModel)
        {
            viewModel.CloseRequested += OnCloseRequested;
        }
    }

    private void OnCloseRequested(object? sender, bool saved)
    {
        _saved = saved;
        Close(saved);
    }
}
