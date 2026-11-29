using System;
using Avalonia;
using ADBPhoneExplorer.App.Services;

namespace ADBPhoneExplorer.App;

internal static class Program
{
    /// <summary>Application entry point.</summary>
    [STAThread]
    public static void Main(string[] args)
    {
        var builder = BuildAvaloniaApp();

        if (args.Contains("--headless-frame"))
        {
            // Mode for automated tests/screenshots: do not open a real window.
            builder.SetupWithoutStarting();
            return;
        }

        builder.StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Avalonia configuration — used both by the application and by the screenshot tool.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
