using System.Text.Json;
using System.Text.Json.Serialization;

namespace ADBPhoneExplorer.Core.Settings;

/// <summary>Настройки приложения (хранятся в JSON в каталоге конфигурации).</summary>
public sealed class AppSettings
{
    public ConnectionSettings Connection { get; set; } = new();

    public AppearanceSettings Appearance { get; set; } = new();

    public BehaviourSettings Behaviour { get; set; } = new();

    public AppSettings Clone() => new()
    {
        Connection = Connection.Clone(),
        Appearance = Appearance.Clone(),
        Behaviour = Behaviour.Clone()
    };
}

/// <summary>Раздел «Соединение».</summary>
public sealed class ConnectionSettings
{
    /// <summary>USB / Wi-Fi / демо-режим.</summary>
    public ConnectionMode Mode { get; set; } = ConnectionMode.Usb;

    /// <summary>Путь к adb (если пусто — ищется в PATH и типовых местах).</summary>
    public string AdbPath { get; set; } = string.Empty;

    /// <summary>Серийный номер устройства; пусто — брать первое доступное.</summary>
    public string DeviceSerial { get; set; } = string.Empty;

    /// <summary>Хост для подключения по Wi-Fi.</summary>
    public string WifiHost { get; set; } = "192.168.1.100";

    /// <summary>Порт ADB по Wi-Fi.</summary>
    public int WifiPort { get; set; } = 5555;

    /// <summary>Подключаться автоматически при запуске.</summary>
    public bool AutoConnect { get; set; } = true;

    /// <summary>Переподключаться при потере связи.</summary>
    public bool ReconnectOnDrop { get; set; } = true;

    /// <summary>Показывать shell-команды в журнале (подробный режим).</summary>
    public bool VerboseCommandLog { get; set; }

    /// <summary>Таймаут одной команды, секунды.</summary>
    public int CommandTimeoutSeconds { get; set; } = 30;

    public ConnectionSettings Clone() => (ConnectionSettings)MemberwiseClone();
}

/// <summary>Способ подключения.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ConnectionMode
{
    /// <summary>Через USB (ADB-сервер на localhost:5037).</summary>
    Usb,

    /// <summary>Через Wi-Fi (adb connect).</summary>
    Wifi,

    /// <summary>Демонстрационный режим — встроенный симулятор телефона.</summary>
    Demo
}

/// <summary>Раздел «Внешний вид» — темы и скины.</summary>
public sealed class AppearanceSettings
{
    /// <summary>Идентификатор скина (см. <c>SkinCatalog</c> в UI-проекте).</summary>
    public string SkinId { get; set; } = "mint";

    /// <summary>Язык интерфейса: en (по умолчанию), ru, de, el.</summary>
    public string Language { get; set; } = "en";

    /// <summary>Светлая/тёмная схема; для скинов с фиксированной схемой игнорируется.</summary>
    public ThemeFlavour Flavour { get; set; } = ThemeFlavour.System;

    /// <summary>Показывать боковую панель.</summary>
    public bool ShowSidebar { get; set; } = true;

    /// <summary>Показывать строку состояния.</summary>
    public bool ShowStatusBar { get; set; } = true;

    /// <summary>Размер шрифта интерфейса.</summary>
    public double FontSize { get; set; } = 13;

    /// <summary>Плотность строк таблицы.</summary>
    public double RowHeight { get; set; } = 26;

    public AppearanceSettings Clone() => (AppearanceSettings)MemberwiseClone();
}

/// <summary>Светлая/тёмная схема.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThemeFlavour
{
    Light,
    Dark,
    System
}

/// <summary>Раздел «Поведение».</summary>
public sealed class BehaviourSettings
{
    /// <summary>Спрашивать подтверждение при удалении.</summary>
    public bool ConfirmDelete { get; set; } = true;

    /// <summary>Обновлять список контактов сразу после подключения.</summary>
    public bool RefreshOnConnect { get; set; } = true;

    /// <summary>Сортировать контакты по фамилии (иначе по имени).</summary>
    public bool SortByLastName { get; set; } = true;

    /// <summary>Показывать контакты без имени.</summary>
    public bool ShowUnnamed { get; set; } = true;

    /// <summary>
    /// Показывать контакты сторонних приложений (Telegram, WhatsApp, Viber…).
    /// По умолчанию загружается только записная книжка телефона.
    /// </summary>
    public bool ShowAppContacts { get; set; }

    /// <summary>Открывать карточку контакта по клику в списке.</summary>
    public bool OpenCardOnRowClick { get; set; } = true;

    /// <summary>Показывать значок в области уведомлений (трее).</summary>
    public bool ShowTrayIcon { get; set; } = true;

    /// <summary>Показывать уведомления о входящих звонках и сообщениях.</summary>
    public bool ShowNotifications { get; set; } = true;

    /// <summary>Последний каталог для импорта/экспорта.</summary>
    public string LastBackupDirectory { get; set; } = string.Empty;

    /// <summary>Запоминать размеры/позицию окна.</summary>
    public bool RememberWindowPlacement { get; set; } = true;

    /// <summary>Ширина главного окна (запоминается при выходе).</summary>
    public double WindowWidth { get; set; }

    /// <summary>Высота главного окна (запоминается при выходе).</summary>
    public double WindowHeight { get; set; }

    /// <summary>Позиция окна по X (запоминается при выходе).</summary>
    public int WindowX { get; set; } = int.MinValue;

    /// <summary>Позиция окна по Y (запоминается при выходе).</summary>
    public int WindowY { get; set; } = int.MinValue;

    /// <summary>Было ли окно развёрнуто на весь экран.</summary>
    public bool WindowMaximized { get; set; }

    /// <summary>Последний открытый раздел (боковая панель).</summary>
    public string LastModule { get; set; } = "contacts.all";

    public BehaviourSettings Clone() => (BehaviourSettings)MemberwiseClone();
}

/// <summary>Чтение и запись настроек в <c>~/.config/ADBPhoneExplorer/settings.json</c>.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public SettingsStore(string? filePath = null)
    {
        FilePath = filePath ?? DefaultPath();
    }

    public string FilePath { get; }

    public static string DefaultDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData).Length > 0
                ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"),
            "ADBPhoneExplorer");

    public static string DefaultPath() => Path.Combine(DefaultDirectory, "settings.json");

    /// <summary>Загружает настройки; при ошибке возвращает значения по умолчанию.</summary>
    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch (Exception)
        {
            return new AppSettings();
        }
    }

    /// <summary>Сохраняет настройки, создавая каталог при необходимости.</summary>
    public void Save(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
    }
}
