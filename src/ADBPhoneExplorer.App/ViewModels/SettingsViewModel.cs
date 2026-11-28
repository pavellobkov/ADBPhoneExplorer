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

/// <summary>An item of the settings section tree.</summary>
public sealed partial class SettingsSection : ObservableObject
{
    public required string Key { get; init; }

    public required string Title { get; init; }

    public string Icon { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A skin preview in the selection list.</summary>
public sealed record SkinPreview(
    string Id,
    string Name,
    string Description,
    IBrush WindowBrush,
    IBrush AccentBrush,
    IBrush SurfaceBrush);

/// <summary>The view model of the settings window.</summary>
public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly AppSettings _original;
    private readonly string _originalSkinId;

    /// <summary>Skin/scheme lists are being rebuilt for a language switch — do not re-apply them.</summary>
    private bool _suppressAppearanceApply;
    private readonly ThemeFlavour _originalFlavour;

    public SettingsViewModel(AppServices services)
    {
        _services = services;
        _original = services.Settings.Clone();

        var settingsFolder = System.IO.Path.GetDirectoryName(_services.SettingsStore.FilePath);
        SettingsFolder = string.IsNullOrEmpty(settingsFolder)
            ? _services.SettingsStore.FilePath
            : Loc.T("Каталог настроек: {0}", settingsFolder);
        _originalSkinId = _original.Appearance.SkinId;
        _originalFlavour = _original.Appearance.Flavour;

        BuildSections();
        Sections[0].IsSelected = true;
        SelectedSection = Sections[0];

        var hiddenColumns = (services.Settings.Behaviour.HiddenContactColumns ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        ShowColumnName = !hiddenColumns.Contains("name", StringComparer.OrdinalIgnoreCase);
        ShowColumnMobile = !hiddenColumns.Contains("mobile", StringComparer.OrdinalIgnoreCase);
        ShowColumnMobile2 = !hiddenColumns.Contains("mobile2", StringComparer.OrdinalIgnoreCase);
        ShowColumnHome = !hiddenColumns.Contains("home", StringComparer.OrdinalIgnoreCase);
        ShowColumnWork = !hiddenColumns.Contains("work", StringComparer.OrdinalIgnoreCase);
        ShowColumnEmail = !hiddenColumns.Contains("email", StringComparer.OrdinalIgnoreCase);
        ShowColumnOrg = !hiddenColumns.Contains("org", StringComparer.OrdinalIgnoreCase);
        ShowColumnSource = !hiddenColumns.Contains("source", StringComparer.OrdinalIgnoreCase);

        BuildSkinPreviews();

        BuildFlavourOptions();
        _selectedLanguage = LanguageOptions.FirstOrDefault(l => l.Code == _original.Appearance.Language)
                            ?? LanguageOptions[0];
        SelectedSkin = Skins.FirstOrDefault(s => s.Id == _original.Appearance.SkinId) ?? Skins[0];
        SelectedFlavour = FlavourOptions.FirstOrDefault(f => f.Value == _original.Appearance.Flavour) ?? FlavourOptions[0];

        // The language can be changed right here in the window: the code-built captions follow it.
        Localizer.Instance.LanguageChanged += OnLanguageChanged;

        // Copy the values from the settings into the editable properties.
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

    /// <summary>true — the settings were saved (OK), false — canceled.</summary>
    public event EventHandler<bool>? CloseRequested;

    /// <summary>Fills the section tree (the titles are localized).</summary>
    private void BuildSections()
    {
        var activeKey = SelectedSection?.Key ?? "connection";
        Sections.Clear();
        Sections.Add(new SettingsSection { Key = "connection", Title = Loc.T("Соединение"), Icon = "M4 12h16M12 4v16" });
        Sections.Add(new SettingsSection { Key = "startup", Title = Loc.T("Запуск"), Icon = "M12 3v10m0 0l4-4m-4 4l-4-4M4 17h16" });
        Sections.Add(new SettingsSection { Key = "appearance", Title = Loc.T("Внешний вид"), Icon = "M12 3a9 9 0 100 18 9 9 0 000-18z" });
        Sections.Add(new SettingsSection { Key = "behaviour", Title = Loc.T("Поведение"), Icon = "M12 8v8m0 0l-3-3m3 3l3-3M4 6h16" });

        var restored = Sections.FirstOrDefault(section => section.Key == activeKey) ?? Sections[0];
        restored.IsSelected = true;
        SelectedSection = restored;
    }

    /// <summary>Fills the skin preview list with the names of the current language.</summary>
    private void BuildSkinPreviews()
    {
        var skinId = SelectedSkin?.Id ?? _originalSkinId;
        Skins.Clear();
        foreach (var skin in SkinCatalog.All)
        {
            var palette = _services.Skins.ResolvePalette(skin, SelectedFlavour?.Value ?? _originalFlavour);
            Skins.Add(new SkinPreview(
                skin.Id,
                skin.LocalizedName,
                skin.LocalizedDescription,
                new SolidColorBrush(Color.Parse(palette.WindowBg)),
                new SolidColorBrush(Color.Parse(palette.Accent)),
                new SolidColorBrush(Color.Parse(palette.SurfaceBg))));
        }

        SelectedSkin = Skins.FirstOrDefault(skin => skin.Id == skinId) ?? Skins[0];
        OnPropertyChanged(nameof(SelectedSkin));
    }

    /// <summary>Fills the colour scheme list with the names of the current language.</summary>
    private void BuildFlavourOptions()
    {
        var flavour = SelectedFlavour?.Value ?? _originalFlavour;
        FlavourOptions.Clear();
        FlavourOptions.Add(new FlavourOption(Loc.T("Как в системе"), ThemeFlavour.System));
        FlavourOptions.Add(new FlavourOption(Loc.T("Светлая"), ThemeFlavour.Light));
        FlavourOptions.Add(new FlavourOption(Loc.T("Тёмная"), ThemeFlavour.Dark));

        SelectedFlavour = FlavourOptions.FirstOrDefault(option => option.Value == flavour) ?? FlavourOptions[0];
        OnPropertyChanged(nameof(SelectedFlavour));
    }

    /// <summary>The language changed inside this window: the code-built captions are rebuilt.</summary>
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        var settingsFolder = System.IO.Path.GetDirectoryName(_services.SettingsStore.FilePath);
        SettingsFolder = string.IsNullOrEmpty(settingsFolder)
            ? _services.SettingsStore.FilePath
            : Loc.T("Каталог настроек: {0}", settingsFolder);

        _suppressAppearanceApply = true;
        try
        {
            BuildSections();
            BuildFlavourOptions();
            BuildSkinPreviews();
        }
        finally
        {
            _suppressAppearanceApply = false;
        }
    }

    /// <summary>Stops listening for language changes (the window is closing).</summary>
    public void Detach() => Localizer.Instance.LanguageChanged -= OnLanguageChanged;

    public ObservableCollection<SettingsSection> Sections { get; } = new();

    public ObservableCollection<SkinPreview> Skins { get; } = new();

    /// <summary>Colour schemes — the captions follow the interface language.</summary>
    public ObservableCollection<FlavourOption> FlavourOptions { get; } = new();

    public ObservableCollection<string> Devices { get; } = new();

    /// <summary>Interface language options (the names are in the languages themselves).</summary>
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

    /// <summary>The selected connection method.</summary>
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

    // Radio buttons are bound to these properties: a "false" value comes from the group
    // when the check mark moves to another button, so such assignments are simply ignored.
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

    /// <summary>The folder with the user settings (it can be opened and deleted).</summary>
    /// <summary>Path to the folder with the user settings (shown in the window).</summary>
    [ObservableProperty]
    private string _settingsFolder = string.Empty;

    /// <summary>Contact table columns: which ones to show.</summary>
    [ObservableProperty]
    private bool _showColumnName = true;

    [ObservableProperty]
    private bool _showColumnMobile = true;

    [ObservableProperty]
    private bool _showColumnMobile2 = true;

    [ObservableProperty]
    private bool _showColumnHome = true;

    [ObservableProperty]
    private bool _showColumnWork = true;

    [ObservableProperty]
    private bool _showColumnEmail = true;

    [ObservableProperty]
    private bool _showColumnOrg = true;

    [ObservableProperty]
    private bool _showColumnSource = true;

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

    /// <summary>Live skin preview on selection.</summary>
    /// <summary>The language is applied immediately — the interface switches on the fly.</summary>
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
        if (value is null || SelectedFlavour is null || _suppressAppearanceApply)
        {
            return;
        }

        _services.Skins.Apply(value.Id, SelectedFlavour.Value);
    }

    partial void OnSelectedFlavourChanged(FlavourOption? value)
    {
        if (value is null || SelectedSkin is null || _suppressAppearanceApply)
        {
            return;
        }

        _services.Skins.Apply(SelectedSkin.Id, value.Value);
    }

    /// <summary>Lets the user point at adb.exe (or the adb binary on Linux/macOS) manually.</summary>
    [RelayCommand]
    private async Task BrowseAdbAsync()
    {
        var initial = AdbPath;
        if (string.IsNullOrWhiteSpace(initial))
        {
            var detected = AdbShellTransport.ResolveAdbPath(null);
            initial = File.Exists(detected) ? Path.GetDirectoryName(detected) ?? string.Empty : string.Empty;
        }

        var picked = await _services.Dialogs
            .PickOpenFileAsync(Loc.T("Выберите файл adb"), "adb", new[] { "exe", "bin", "*" })
            .ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(picked))
        {
            return;
        }

        AdbPath = picked;
        AdbVersionText = Loc.T("Путь к adb выбран: {0}", picked);
    }

    /// <summary>
    /// Downloads Android SDK Platform-Tools through the application and points the settings at
    /// the unpacked adb. When the download fails, the official page is opened instead.
    /// </summary>
    [RelayCommand]
    private async Task DownloadPlatformToolsAsync()
    {
        IsBusy = true;
        AdbVersionText = Loc.T("Загрузка platform-tools…");

        try
        {
            var progress = new Progress<double>(percent =>
                AdbVersionText = Loc.T("Загрузка platform-tools: {0} %", percent.ToString("0")));

            var adb = await PlatformToolsInstaller.EnsureAsync(progress: progress).ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(adb))
            {
                AdbVersionText = Loc.T("Не удалось скачать platform-tools — открываю страницу загрузки.");
                await _services.Shell
                    .OpenUrlAsync("https://developer.android.com/studio/releases/platform-tools")
                    .ConfigureAwait(true);
                return;
            }

            AdbPath = adb;
            AdbVersionText = Loc.T("platform-tools установлены: {0}", adb);
        }
        finally
        {
            IsBusy = false;
        }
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
            var searched = string.Join(", ", AdbLocator.Candidates(AdbPath).Take(4));
            AdbVersionText = version is null
                ? Loc.T("ADB не найден ({0}). Установите Android SDK Platform-Tools и укажите путь к adb вручную или добавьте его папку в PATH. Проверялись, например: {1}", path, searched)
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
                HiddenContactColumns = BuildHiddenColumns(),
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
            // Saving the settings must not "lock" the window: report it and leave the window open.
            _ = _services.Dialogs.ShowErrorAsync(Loc.T("Не удалось сохранить настройки"), ex.Message);
        }
    }

    /// <summary>Builds the list of hidden contact table columns.</summary>
    private string BuildHiddenColumns()
    {
        var hidden = new List<string>();
        if (!ShowColumnName) hidden.Add("name");
        if (!ShowColumnMobile) hidden.Add("mobile");
        if (!ShowColumnMobile2) hidden.Add("mobile2");
        if (!ShowColumnHome) hidden.Add("home");
        if (!ShowColumnWork) hidden.Add("work");
        if (!ShowColumnEmail) hidden.Add("email");
        if (!ShowColumnOrg) hidden.Add("org");
        if (!ShowColumnSource) hidden.Add("source");
        return string.Join(",", hidden);
    }

    [RelayCommand]
    private void Cancel()
    {
        try
        {
            // Restore the original skin and language if the user changed their mind.
            _services.Skins.Apply(_originalSkinId, _originalFlavour);
            _services.ApplyLanguage(_original.Appearance.Language);
        }
        finally
        {
            CloseRequested?.Invoke(this, false);
        }
    }
}
