using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.App.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();

        // The version comes from the assembly: the single source is <Version> in Directory.Build.props.
        var version = typeof(AboutWindow).Assembly.GetName().Version;
        var text = version is null ? "1.0.1" : version.ToString(3);
        if (this.FindControl<TextBlock>("VersionTextBlock") is { } versionText)
        {
            versionText.Text = Loc.T("Версия {0} · .NET 8 · Avalonia UI", text);
        }
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    /// <summary>Opens the author's page in the system browser.</summary>
    private async void OnOpenAuthorPage(object? sender, RoutedEventArgs e)
    {
        var launcher = TopLevel.GetTopLevel(this)?.Launcher;
        if (launcher is not null)
        {
            await launcher.LaunchUriAsync(new Uri("https://linkedin.com/in/pavellobkov"));
        }
    }
}
