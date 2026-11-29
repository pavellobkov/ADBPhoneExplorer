using Avalonia;
using Avalonia.Controls;
using ADBPhoneExplorer.App.Skins;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Services;
using ADBPhoneExplorer.Core.Settings;

namespace ADBPhoneExplorer.App.Services;

/// <summary>
/// Application container: settings, skin manager, phone session and helper services.
/// </summary>
public sealed class AppServices
{
    private readonly Application _application;

    public AppServices(Application application)
    {
        _application = application;

        // The environment variable lets the screenshot tool and automated tests work
        // with their own settings file and leave the user's configuration untouched.
        var settingsPath = Environment.GetEnvironmentVariable("ADBPE_SETTINGS_PATH");
        SettingsStore = new SettingsStore(string.IsNullOrWhiteSpace(settingsPath) ? null : settingsPath);
        Session = new DeviceSession();
        Skins = new SkinManager(application);
        SyncService = new ContactSyncService();
        Settings = SettingsStore.Load();
        Shell = new WindowService(this);
        Notifications = new NotificationService(this);
    }

    public SettingsStore SettingsStore { get; }

    public AppSettings Settings { get; private set; }

    public SkinManager Skins { get; }

    public DeviceSession Session { get; }

    public ContactSyncService SyncService { get; }

    /// <summary>Opening child windows (contact card, settings, tools).</summary>
    public IWindowService Shell { get; }

    /// <summary>Notifications about incoming calls and messages.</summary>
    public NotificationService Notifications { get; }

    /// <summary>Dialogs (the implementation is supplied by the window).</summary>
    public IDialogService Dialogs { get; private set; } = new NullDialogService();

    /// <summary>Settings changed (skin, color scheme, behavior).</summary>
    public event EventHandler? SettingsChanged;

    /// <summary>Initialization: apply the language and skin from the settings.</summary>
    public void Initialize()
    {
        DiagnosticsLog.Mark("запуск", $"настройки: {SettingsStore.FilePath}");
        UiWatchdog.Start();

        ApplyLanguage(Settings.Appearance.Language);
        Skins.Apply(Settings.Appearance.SkinId, Settings.Appearance.Flavour);
        _application.ActualThemeVariantChanged += (_, _) =>
        {
            if (Settings.Appearance.Flavour == ThemeFlavour.System)
            {
                Skins.Apply(Settings.Appearance.SkinId, ThemeFlavour.System);
            }
        };
    }

    /// <summary>Registers the dialog service (called by the main window).</summary>
    public void RegisterDialogs(IDialogService dialogs)
    {
        Dialogs = dialogs;
    }

    /// <summary>Applies and saves the settings.</summary>
    public void ApplySettings(AppSettings settings, bool persist = true)
    {
        var started = Environment.TickCount64;
        DiagnosticsLog.Mark("настройки: применяю",
            $"скин={settings.Appearance.SkinId}, схема={settings.Appearance.Flavour}, язык={settings.Appearance.Language}");

        Settings = settings;

        if (persist)
        {
            DiagnosticsLog.Mark("настройки: запись файла");
            SettingsStore.Save(Settings);
        }

        DiagnosticsLog.Mark("настройки: скин");
        Skins.Apply(Settings.Appearance.SkinId, Settings.Appearance.Flavour);
        DiagnosticsLog.Mark("настройки: язык");
        ApplyLanguage(Settings.Appearance.Language);
        DiagnosticsLog.Mark("настройки: событие");
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        DiagnosticsLog.Mark("настройки: применены", $"{Environment.TickCount64 - started} мс");
    }

    /// <summary>Switches the interface language.</summary>
    public void ApplyLanguage(string? code)
    {
        var language = string.IsNullOrWhiteSpace(code) ? Language.English : LanguageInfo.FromCode(code);
        Localizer.Instance.SetLanguage(language);
    }

    public void SaveSettings()
    {
        try
        {
            SettingsStore.Save(Settings);
        }
        catch (Exception)
        {
            // Saving the settings must not get in the way of closing the application.
        }
    }

    /// <summary>Default backup folder.</summary>
    public string BackupDirectory =>
        string.IsNullOrWhiteSpace(Settings.Behaviour.LastBackupDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : Settings.Behaviour.LastBackupDirectory;

    /// <summary>Main window (for dialogs and modal windows).</summary>
    public Window? MainWindow { get; set; }
}
