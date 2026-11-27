using Avalonia;
using Avalonia.Controls;
using ADBPhoneExplorer.App.Skins;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Services;
using ADBPhoneExplorer.Core.Settings;

namespace ADBPhoneExplorer.App.Services;

/// <summary>
/// Контейнер приложения: настройки, скин-менеджер, сессия с телефоном и вспомогательные сервисы.
/// </summary>
public sealed class AppServices
{
    private readonly Application _application;

    public AppServices(Application application)
    {
        _application = application;

        // Переменная окружения позволяет инструменту скриншотов и автотестам работать
        // с собственным файлом настроек и не трогать конфигурацию пользователя.
        var settingsPath = Environment.GetEnvironmentVariable("MPE_SETTINGS_PATH");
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

    /// <summary>Открытие дочерних окон (карточка, настройки, инструменты).</summary>
    public IWindowService Shell { get; }

    /// <summary>Уведомления о входящих звонках и сообщениях.</summary>
    public NotificationService Notifications { get; }

    /// <summary>Диалоги (реализация подставляется окном).</summary>
    public IDialogService Dialogs { get; private set; } = new NullDialogService();

    /// <summary>Настройки изменились (скин, схема, поведение).</summary>
    public event EventHandler? SettingsChanged;

    /// <summary>Инициализация: применяем язык и скин из настроек.</summary>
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

    /// <summary>Регистрирует сервис диалогов (вызывается главным окном).</summary>
    public void RegisterDialogs(IDialogService dialogs)
    {
        Dialogs = dialogs;
    }

    /// <summary>Применяет и сохраняет настройки.</summary>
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

    /// <summary>Переключает язык интерфейса.</summary>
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
            // Сохранение настроек не должно мешать закрытию приложения.
        }
    }

    /// <summary>Каталог для бэкапов по умолчанию.</summary>
    public string BackupDirectory =>
        string.IsNullOrWhiteSpace(Settings.Behaviour.LastBackupDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : Settings.Behaviour.LastBackupDirectory;

    /// <summary>Главное окно (для диалогов и модальных окон).</summary>
    public Window? MainWindow { get; set; }
}
