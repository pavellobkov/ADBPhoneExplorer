using System.Text.Json;
using System.Text.Json.Serialization;

namespace ADBPhoneExplorer.Core.Settings;

/// <summary>Application settings (stored as JSON in the configuration folder).</summary>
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

/// <summary>"Connection" section.</summary>
public sealed class ConnectionSettings
{
    /// <summary>USB / Wi-Fi / demo mode.</summary>
    public ConnectionMode Mode { get; set; } = ConnectionMode.Usb;

    /// <summary>Path to adb (when empty, PATH and typical locations are searched).</summary>
    public string AdbPath { get; set; } = string.Empty;

    /// <summary>Device serial; when empty the first available device is used.</summary>
    public string DeviceSerial { get; set; } = string.Empty;

    /// <summary>Host for the Wi-Fi connection.</summary>
    public string WifiHost { get; set; } = "192.168.1.100";

    /// <summary>ADB port for the Wi-Fi connection.</summary>
    public int WifiPort { get; set; } = 5555;

    /// <summary>
    /// Previously used Wi-Fi phones ("host:port", comma separated). adb forgets a phone as soon as
    /// it leaves the network, so the application reconnects to these addresses when the list is
    /// refreshed — otherwise a phone that came back to Wi-Fi stays invisible.
    /// </summary>
    public string KnownWifiDevices { get; set; } = string.Empty;

    /// <summary>Connect automatically on startup.</summary>
    public bool AutoConnect { get; set; } = true;

    /// <summary>Reconnect after the connection is lost.</summary>
    public bool ReconnectOnDrop { get; set; } = true;

    /// <summary>Show shell commands in the log (verbose mode).</summary>
    public bool VerboseCommandLog { get; set; }

    /// <summary>Timeout of a single command, seconds.</summary>
    public int CommandTimeoutSeconds { get; set; } = 30;

    public ConnectionSettings Clone() => (ConnectionSettings)MemberwiseClone();
}

/// <summary>Connection method.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ConnectionMode
{
    /// <summary>Over USB (ADB server on localhost:5037).</summary>
    Usb,

    /// <summary>Over Wi-Fi (adb connect).</summary>
    Wifi,

    /// <summary>Demo mode — the built-in phone simulator.</summary>
    Demo
}

/// <summary>"Appearance" section — themes and skins.</summary>
public sealed class AppearanceSettings
{
    /// <summary>Skin identifier (see <c>SkinCatalog</c> in the UI project).</summary>
    public string SkinId { get; set; } = "mint";

    /// <summary>Interface language: en (default), ru, de, el, es, fr, it, kk, sr.</summary>
    public string Language { get; set; } = "en";

    /// <summary>Light/dark flavour; ignored for skins with a fixed flavour.</summary>
    public ThemeFlavour Flavour { get; set; } = ThemeFlavour.System;

    /// <summary>Show the side bar.</summary>
    public bool ShowSidebar { get; set; } = true;

    /// <summary>Show the status bar.</summary>
    public bool ShowStatusBar { get; set; } = true;

    /// <summary>Interface font size.</summary>
    public double FontSize { get; set; } = 13;

    /// <summary>Table row density.</summary>
    public double RowHeight { get; set; } = 26;

    public AppearanceSettings Clone() => (AppearanceSettings)MemberwiseClone();
}

/// <summary>Light/dark flavour.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThemeFlavour
{
    Light,
    Dark,
    System
}

/// <summary>"Behaviour" section.</summary>
public sealed class BehaviourSettings
{
    /// <summary>Ask for confirmation before deleting.</summary>
    public bool ConfirmDelete { get; set; } = true;

    /// <summary>Reload contacts right after connecting.</summary>
    public bool RefreshOnConnect { get; set; } = true;

    /// <summary>Sort contacts by last name (otherwise by first name).</summary>
    public bool SortByLastName { get; set; } = true;

    /// <summary>Show contacts without a name.</summary>
    public bool ShowUnnamed { get; set; } = true;

    /// <summary>
    /// Show contacts of third-party applications (Telegram, WhatsApp, Viber…).
    /// By default only the phone book of the phone is loaded.
    /// </summary>
    public bool ShowAppContacts { get; set; }

    /// <summary>Open the contact card on a click in the list.</summary>
    public bool OpenCardOnRowClick { get; set; } = true;

    /// <summary>Show the notification area (tray) icon.</summary>
    public bool ShowTrayIcon { get; set; } = true;

    /// <summary>Show notifications about incoming calls and messages.</summary>
    public bool ShowNotifications { get; set; } = true;

    /// <summary>Hidden contacts table columns (comma separated: name,mobile,…).</summary>
    public string HiddenContactColumns { get; set; } = string.Empty;

    /// <summary>Last directory used for import/export.</summary>
    public string LastBackupDirectory { get; set; } = string.Empty;

    /// <summary>Remember window size and position.</summary>
    public bool RememberWindowPlacement { get; set; } = true;

    /// <summary>Main window width (remembered on exit).</summary>
    public double WindowWidth { get; set; }

    /// <summary>Main window height (remembered on exit).</summary>
    public double WindowHeight { get; set; }

    /// <summary>Window position X (remembered on exit).</summary>
    public int WindowX { get; set; } = int.MinValue;

    /// <summary>Window position Y (remembered on exit).</summary>
    public int WindowY { get; set; } = int.MinValue;

    /// <summary>Whether the window was maximized.</summary>
    public bool WindowMaximized { get; set; }

    /// <summary>Last opened section (side bar).</summary>
    public string LastModule { get; set; } = "contacts.all";

    public BehaviourSettings Clone() => (BehaviourSettings)MemberwiseClone();
}

/// <summary>Reading and writing settings in <c>~/.config/ADBPhoneExplorer/settings.json</c>.</summary>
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

    /// <summary>Loads settings; on error returns the defaults.</summary>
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

    /// <summary>Saves settings, creating the folder when needed.</summary>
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
