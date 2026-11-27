using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.App.Skins;
using ADBPhoneExplorer.Core.Adb;
using ADBPhoneExplorer.Core.Settings;
using Avalonia.Media;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>Пункт дерева разделов настроек.</summary>
public sealed partial class SettingsSection : ObservableObject
{
    public required string Key { get; init; }

    public required string Title { get; init; }

    public string Icon { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Превью скина в списке выбора.</summary>
public sealed record SkinPreview(
    string Id,
    string Name,
    string Description,
    IBrush WindowBrush,
    IBrush AccentBrush,
    IBrush SurfaceBrush);

/// <summary>Модель представления окна настроек.</summary>
public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly AppSettings _original;
    private readonly string _originalSkinId;
    private readonly ThemeFlavour _originalFlavour;

    public SettingsViewModel(AppServices services)
    {
        _services = services;
        _original = services.Settings.Clone();
        _originalSkinId = _original.Appearance.SkinId;
        _originalFlavour = _original.Appearance.Flavour;

        Sections.Add(new SettingsSection { Key = "connection", Title = Loc.T("Соединение"), Icon = "M4 12h16M12 4v16" });
        Sections.Add(new SettingsSection { Key = "startup", Title = Loc.T("Запуск"), Icon = "M12 3v10m0 0l4-4m-4 4l-4-4M4 17h16" });
        Sections.Add(new SettingsSection { Key = "appearance", Title = Loc.T("Внешний вид"), Icon = "M12 3a9 9 0 100 18 9 9 0 000-18z" });
        Sections.Add(new SettingsSection { Key = "behaviour", Title = Loc.T("Поведение"), Icon = "M12 8v8m0 0l-3-3m3 3l3-3M4 6h16" });
        Sections[0].IsSelected = true;
        SelectedSection = Sections[0];

        foreach (var skin in SkinCatalog.All)
        {
            var palette = services.Skins.ResolvePalette(skin, _originalFlavour);
            Skins.Add(new SkinPreview(
                skin.Id,
                skin.Name,
                skin.Description,
                new SolidColorBrush(Color.Parse(palette.WindowBg)),
                new SolidColorBrush(Color.Parse(palette.Accent)),
                new SolidColorBrush(Color.Parse(palette.SurfaceBg))));
        }

        _selectedLanguage = LanguageOptions.FirstOrDefault(l => l.Code == _original.Appearance.Language)
                            ?? LanguageOptions[0];
        SelectedSkin = Skins.FirstOrDefault(s => s.Id == _original.Appearance.SkinId) ?? Skins[0];
        SelectedFlavour = FlavourOptions.FirstOrDefault(f => f.Value == _original.Appearance.Flavour) ?? FlavourOptions[0];

        // Переносим значения из настроек в редактируемые свойства.
        Mode = _original.Connection.Mode;
        AdbPath = _original.Connection.AdbPath;
        DeviceSerial = _original.Connection.DeviceSerial;
        WifiHost = _original.Connection.WifiHost;
        WifiPort = _original.Connection.WifiPort;
        AutoConnect = _original.Connection.AutoConnect;
        ReconnectOnDrop = _original.Connection.ReconnectOnDrop;
        VerboseCommandLog = _original.Connection.VerboseCommandLog;
        CommandTimeout = _original.Connection.CommandTimeoutSeconds;

        ShowSidebar = _original.Appearance.ShowSidebar;
        ShowStatusBar = _original.Appearance.ShowStatusBar;
        FontSize = _original.Appearance.FontSize;
        RowHeight = _original.Appearance.RowHeight;

        RememberWindowPlacement = _original.Behaviour.RememberWindowPlacement;
        ConfirmDelete = _original.Behaviour.ConfirmDelete;
        RefreshOnConnect = _original.Behaviour.RefreshOnConnect;
        SortByLastName = _original.Behaviour.SortByLastName;
        ShowUnnamed = _original.Behaviour.ShowUnnamed;
        ShowAppContacts = _original.Behaviour.ShowAppContacts;
        ShowNotifications = _original.Behaviour.ShowNotifications;
        OpenCardOnRowClick = _original.Behaviour.OpenCardOnRowClick;
        ShowTrayIcon = _original.Behaviour.ShowTrayIcon;

        AdbVersionText = Loc.T("ADB не проверен");
    }

    /// <summary>true — настройки сохранены (OK), false — отмена.</summary>
    public event EventHandler<bool>? CloseRequested;

    public ObservableCollection<SettingsSection> Sections { get; } = new();

    public ObservableCollection<SkinPreview> Skins { get; } = new();

    public IReadOnlyList<FlavourOption> FlavourOptions { get; } = new List<FlavourOption>
    {
        new(Loc.T("Как в системе"), ThemeFlavour.System),
        new(Loc.T("Светлая"), ThemeFlavour.Light),
        new(Loc.T("Тёмная"), ThemeFlavour.Dark)
    };

    public ObservableCollection<string> Devices { get; } = new();

    /// <summary>Варианты языка интерфейса (названия — на самих языках).</summary>
    public IReadOnlyList<LanguageOption> LanguageOptions { get; } = LanguageInfo.All
        .Select(language => new LanguageOption(language.Code(), language.NativeName()))
        .ToList();

    [ObservableProperty]
    private LanguageOption? _selectedLanguage;

    [ObservableProperty]
    private SettingsSection? _selectedSection;

    [ObservableProperty]
    private SkinPreview? _selectedSkin;

    [ObservableProperty]
    private FlavourOption? _selectedFlavour;

    private ConnectionMode _mode = ConnectionMode.Usb;

    /// <summary>Выбранный способ подключения.</summary>
    public ConnectionMode Mode
    {
        get => _mode;
        set
        {
            if (!SetProperty(ref _mode, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsUsbMode));
            OnPropertyChanged(nameof(IsWifiMode));
            OnPropertyChanged(nameof(IsDemoMode));
        }
    }

    // Радиокнопки привязываются к этим свойствам: «ложное» значение приходит от группы,
    // когда галочка переходит на другую кнопку, поэтому такие записи просто игнорируются.
    public bool IsUsbMode
    {
        get => Mode == ConnectionMode.Usb;
        set { if (value) Mode = ConnectionMode.Usb; }
    }

    public bool IsWifiMode
    {
        get => Mode == ConnectionMode.Wifi;
        set { if (value) Mode = ConnectionMode.Wifi; }
    }

    public bool IsDemoMode
    {
        get => Mode == ConnectionMode.Demo;
        set { if (value) Mode = ConnectionMode.Demo; }
    }

    [ObservableProperty]
    private string _adbPath = string.Empty;

    [ObservableProperty]
    private string _deviceSerial = string.Empty;

    [ObservableProperty]
    private string _wifiHost = string.Empty;

    [ObservableProperty]
    private int _wifiPort = 5555;

    [ObservableProperty]
    private bool _autoConnect = true;

    [ObservableProperty]
    private bool _reconnectOnDrop = true;

    [ObservableProperty]
    private bool _verboseCommandLog;

    [ObservableProperty]
    private int _commandTimeout = 30;

    [ObservableProperty]
    private bool _showSidebar = true;

    [ObservableProperty]
    private bool _showStatusBar = true;

    [ObservableProperty]
    private double _fontSize = 13;

    [ObservableProperty]
    private double _rowHeight = 26;

    [ObservableProperty]
    private bool _rememberWindowPlacement = true;

    [ObservableProperty]
    private bool _confirmDelete = true;

    [ObservableProperty]
    private bool _refreshOnConnect = true;

    [ObservableProperty]
    private bool _sortByLastName = true;

    [ObservableProperty]
    private bool _showUnnamed = true;

    [ObservableProperty]
    private bool _showAppContacts;

    [ObservableProperty]
    private bool _showNotifications = true;

    [ObservableProperty]
    private bool _openCardOnRowClick = true;

    [ObservableProperty]
    private bool _showTrayIcon = true;

    [ObservableProperty]
    private string _adbVersionText = string.Empty;

    [ObservableProperty]
    private string _settingsPath = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    public bool IsConnectionSection => SelectedSection?.Key == "connection";

    public bool IsStartupSection => SelectedSection?.Key == "startup";

    public bool IsAppearanceSection => SelectedSection?.Key == "appearance";

    public bool IsBehaviourSection => SelectedSection?.Key == "behaviour";

    partial void OnSelectedSectionChanged(SettingsSection? value)
    {
        if (value is null)
        {
            return;
        }

        foreach (var section in Sections)
        {
            section.IsSelected = ReferenceEquals(section, value);
        }

        OnPropertyChanged(nameof(IsConnectionSection));
        OnPropertyChanged(nameof(IsStartupSection));
        OnPropertyChanged(nameof(IsAppearanceSection));
        OnPropertyChanged(nameof(IsBehaviourSection));
    }

    /// <summary>Живое превью скина при выборе.</summary>
    /// <summary>Язык применяется сразу — интерфейс переключается на лету.</summary>
    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (value is null)
        {
            return;
        }

        _services.ApplyLanguage(value.Code);
    }

    partial void OnSelectedSkinChanged(SkinPreview? value)
    {
        if (value is null || SelectedFlavour is null)
        {
            return;
        }

        _services.Skins.Apply(value.Id, SelectedFlavour.Value);
    }

    partial void OnSelectedFlavourChanged(FlavourOption? value)
    {
        if (value is null || SelectedSkin is null)
        {
            return;
        }

        _services.Skins.Apply(SelectedSkin.Id, value.Value);
    }

    [RelayCommand]
    private async Task CheckAdbAsync()
    {
        IsBusy = true;
        AdbVersionText = Loc.T("Проверка ADB…");
        try
        {
            var path = AdbShellTransport.ResolveAdbPath(AdbPath);
            var version = await AdbShellTransport.ProbeAdbVersionAsync(path).ConfigureAwait(true);
            AdbVersionText = version is null
                ? Loc.T("ADB не найден по пути «{0}». Установите пакет adb или укажите путь вручную.", path)
                : version + Environment.NewLine + Loc.T("Путь: {0}", path);

            var found = (await AdbShellTransport.ListDevicesAsync(path).ConfigureAwait(true)).Count;
            SettingsPath = _services.SettingsStore.FilePath + Environment.NewLine +
                           Loc.T("Устройств найдено: {0}", found);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshDevicesAsync()
    {
        IsBusy = true;
        try
        {
            Devices.Clear();
            var path = AdbShellTransport.ResolveAdbPath(AdbPath);
            var devices = await AdbShellTransport.ListDevicesAsync(path).ConfigureAwait(true);
            if (devices.Count == 0)
            {
                Devices.Add(Loc.T("(нет устройств — проверьте кабель и отладку по USB)"));
            }
            else
            {
                foreach (var device in devices)
                {
                    Devices.Add($"{device.Serial}  ·  {device.State}  ·  {device.Model}");
                }
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Save()
    {
        try
        {
        var settings = new AppSettings
        {
            Connection = new ConnectionSettings
            {
                Mode = Mode,
                AdbPath = AdbPath.Trim(),
                DeviceSerial = DeviceSerial.Trim(),
                WifiHost = WifiHost.Trim(),
                WifiPort = WifiPort <= 0 ? 5555 : WifiPort,
                AutoConnect = AutoConnect,
                ReconnectOnDrop = ReconnectOnDrop,
                VerboseCommandLog = VerboseCommandLog,
                CommandTimeoutSeconds = CommandTimeout <= 0 ? 30 : CommandTimeout
            },
            Appearance = new AppearanceSettings
            {
                SkinId = SelectedSkin?.Id ?? _original.Appearance.SkinId,
                Language = SelectedLanguage?.Code ?? _original.Appearance.Language,
                Flavour = SelectedFlavour?.Value ?? _original.Appearance.Flavour,
                ShowSidebar = ShowSidebar,
                ShowStatusBar = ShowStatusBar,
                FontSize = FontSize,
                RowHeight = RowHeight
            },
            Behaviour = new BehaviourSettings
            {
                ConfirmDelete = ConfirmDelete,
                RefreshOnConnect = RefreshOnConnect,
                SortByLastName = SortByLastName,
                ShowUnnamed = ShowUnnamed,
                ShowAppContacts = ShowAppContacts,
                ShowNotifications = ShowNotifications,
                OpenCardOnRowClick = OpenCardOnRowClick,
                ShowTrayIcon = ShowTrayIcon,
                LastBackupDirectory = _original.Behaviour.LastBackupDirectory,
                RememberWindowPlacement = RememberWindowPlacement
            }
        };

            DiagnosticsLog.Mark("настройки: нажато «Сохранить»");
            _services.ApplySettings(settings);
            DiagnosticsLog.Mark("настройки: закрываю окно");
            CloseRequested?.Invoke(this, true);
            DiagnosticsLog.Mark("настройки: окно закрыто");
        }
        catch (Exception ex)
        {
            // Сохранение настроек не должно «запирать» окно: сообщаем и оставляем его открытым.
            _ = _services.Dialogs.ShowErrorAsync(Loc.T("Не удалось сохранить настройки"), ex.Message);
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        try
        {
            // Возвращаем исходные скин и язык, если пользователь передумал.
            _services.Skins.Apply(_originalSkinId, _originalFlavour);
            _services.ApplyLanguage(_original.Appearance.Language);
        }
        finally
        {
            CloseRequested?.Invoke(this, false);
        }
    }
}
