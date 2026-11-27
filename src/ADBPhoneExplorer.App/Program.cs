using System;
using Avalonia;
using ADBPhoneExplorer.App.Services;

namespace ADBPhoneExplorer.App;

internal static class Program
{
    /// <summary>Точка входа приложения.</summary>
    [STAThread]
    public static void Main(string[] args)
    {
        var builder = BuildAvaloniaApp();

        if (args.Contains("--headless-frame"))
        {
            // Режим для автотестов/скриншотов: не открываем настоящее окно.
            builder.SetupWithoutStarting();
            return;
        }

        builder.StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Конфигурация Avalonia — используется и приложением, и инструментом скриншотов.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
