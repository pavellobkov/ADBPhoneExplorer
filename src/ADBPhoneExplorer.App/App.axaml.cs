using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.App.ViewModels;
using ADBPhoneExplorer.App.Views;

namespace ADBPhoneExplorer.App;

public partial class App : Application
{
    /// <summary>Global service container (a minimal "service locator").</summary>
    public static AppServices Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        // Every window of the application gets the same 256×256 icon. On X11 it is published as
        // _NET_WM_ICON, so the taskbar/sidebar scales it instead of showing a placeholder glyph.
        Styles.Add(new Style(selector => selector.OfType<Window>())
        {
            Setters =
            {
                new Setter(Window.IconProperty, AppIcons.Default)
            }
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Services ??= new AppServices(this);
        Services.Initialize();

        // In headless mode (screenshots, automated tests) the tool creates the window itself.
        var headless = Environment.GetEnvironmentVariable("ADBPE_HEADLESS") == "1";

        if (!headless && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var viewModel = new MainWindowViewModel(Services, Services.Shell);
            var window = new MainWindow
            {
                DataContext = viewModel
            };

            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, _) => Services.SaveSettings();
            _ = viewModel.StartupAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
