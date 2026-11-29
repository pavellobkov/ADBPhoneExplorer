using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using ADBPhoneExplorer.App.Services;
using Path = Avalonia.Controls.Shapes.Path;

namespace ADBPhoneExplorer.App.Views;

/// <summary>Universal dialog: message, confirmation, error.</summary>
public partial class MessageDialog : Window
{
    public MessageDialog()
    {
        InitializeComponent();

        // Esc always closes the dialog, also when only "OK" is visible: a window that cannot be
        // closed is worse than any error message.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private void OnPreviewKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key != Avalonia.Input.Key.Escape || e.Handled)
        {
            return;
        }

        e.Handled = true;
        var cancel = this.FindControl<Button>("CancelButton");
        Close(cancel is null || !cancel.IsVisible);
    }

    public MessageDialog(
        string title,
        string message,
        string okText = "OK",
        string? cancelText = null,
        string icon = "info")
        : this()
    {
        Title = title;
        this.FindControl<TextBlock>("TitleText")!.Text = title;
        this.FindControl<SelectableTextBlock>("MessageText")!.Text = message;

        var ok = this.FindControl<Button>("OkButton")!;
        ok.Content = okText;

        var cancel = this.FindControl<Button>("CancelButton")!;
        if (cancelText is null)
        {
            cancel.IsVisible = false;
        }
        else
        {
            cancel.Content = cancelText;
            ok.IsDefault = false;
        }

        var iconPath = this.FindControl<Path>("IconPath")!;
        iconPath.Data = Geometry.Parse(icon switch
        {
            "error" => "M12 2l10 18H2L12 2zm-1 6v6h2V8h-2zm0 8v2h2v-2h-2z",
            "question" => "M12 2a10 10 0 100 20 10 10 0 000-20zm1 15h-2v-2h2v2zm0-3h-2V7h2v7z",
            _ => "M12 2a10 10 0 100 20 10 10 0 000-20zm1 15h-2v-7h2v7zm0-9h-2V6h2v2z"
        });
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    /// <summary>Copies the title and text to the clipboard — the error can be forwarded as text.</summary>
    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        var title = this.FindControl<TextBlock>("TitleText")?.Text ?? Title ?? string.Empty;
        var message = this.FindControl<SelectableTextBlock>("MessageText")?.Text ?? string.Empty;

        var clipboard = Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(ErrorLog.BuildCopyText(title, message));
        }

        var status = this.FindControl<TextBlock>("CopyStatus");
        if (status is not null)
        {
            status.IsVisible = true;
        }

        // Also add it to the error log — in case the window has already been closed.
        ErrorLog.Record(title, message);
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
