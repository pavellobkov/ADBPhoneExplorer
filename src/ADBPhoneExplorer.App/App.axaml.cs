using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.App.ViewModels;
using ADBPhoneExplorer.App.Views;

namespace ADBPhoneExplorer.App;

public partial class App : Application
{
    /// <summary>Глобальный контейнер сервисов (минимальный «локатор сервисов»).</summary>
    public static AppServices Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Services ??= new AppServices(this);
        Services.Initialize();

        // В headless-режиме (скриншоты, автотесты) окно создаёт сам инструмент.
        var headless = Environment.GetEnvironmentVariable("MPE_HEADLESS") == "1";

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
