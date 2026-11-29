using System.Globalization;
using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Adb;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Services;
using ADBPhoneExplorer.Core.Settings;
using ADBPhoneExplorer.Core.ImportExport;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>Active module of the central area.</summary>
public enum DataModule
{
    Contacts,
    Calls,
    Messages,
    Bookmarks,
    Events,
    Files
}

/// <summary>View model of the main window.</summary>
public sealed partial class MainWindowViewModel : ViewModelBase
{
    private Avalonia.Threading.DispatcherTimer? _watchdog;
    private CancellationTokenSource? _pendingSearch;
    private CancellationTokenSource? _readOperation;

    /// <summary>The current connection attempt (it can be cancelled with the "Stop" button).</summary>
    private CancellationTokenSource? _connectOperation;
    private bool _operationStoppedByUser;
    private bool _refreshSelectedModule;
    private bool _isWatchdogBusy;

    private readonly AppServices _services;
    private readonly DeviceSession _session;
    private readonly IWindowService _windows;

    private List<Contact> _allContacts = new();
    private List<CallLogEntry> _allCalls = new();
    private List<SmsMessage> _allMessages = new();
    private List<Bookmark> _allBookmarks = new();
    private List<CalendarEvent> _allEvents = new();
    private List<ContactGroup> _groups = new();
    private List<ContactAccount> _accounts = new();

    public MainWindowViewModel(AppServices services, IWindowService windows)
    {
        _services = services;
        _windows = windows;
        _session = services.Session;
        Files = new FileBrowserViewModel(services);

        BuildSidebar();

        _session.StateChanged += OnSessionStateChanged;
        _session.ConnectionLost += OnConnectionLost;
        _session.CommandLogged += OnCommandLogged;
        Localizer.Instance.LanguageChanged += (_, _) => Dispatcher.UIThread.Post(OnLanguageChanged);

        IsSidebarVisible = services.Settings.Appearance.ShowSidebar;
        IsStatusBarVisible = services.Settings.Appearance.ShowStatusBar;
        UiFontSize = services.Settings.Appearance.FontSize > 0 ? services.Settings.Appearance.FontSize : 13;
        RowHeight = services.Settings.Appearance.RowHeight > 0 ? services.Settings.Appearance.RowHeight : 26;
        ShowVerboseCommand = services.Settings.Connection.VerboseCommandLog;

        Skins = services.Skins;
        // Fields are filled directly: OnSelectedSkinChanged persists the settings,
        // and nothing needs to be saved at application start.
        RebuildAppearanceOptions();

        UpdateConnectionUi();

        // Return to the section that was open on close (the "remember" setting).
        var lastKey = services.Settings.Behaviour.LastModule;
        ActiveSidebarItem = FindSidebarItem(string.IsNullOrWhiteSpace(lastKey) ? "contacts.all" : lastKey)
                            ?? FindSidebarItem("contacts.all");
        if (ActiveSidebarItem is not null)
        {
            ActiveSidebarItem.IsActive = true;
            ActiveModuleTitle = ActiveSidebarItem.Title;
            ActiveModule = ActiveSidebarItem.Key.Split('.')[0] switch
            {
                "calls" => DataModule.Calls,
                "messages" => DataModule.Messages,
                "bookmarks" => DataModule.Bookmarks,
                "events" => DataModule.Events,
                "files" => DataModule.Files,
                _ => DataModule.Contacts
            };
        }
    }

    // ------------------------------------------------------------------ state --

    /// <summary>Phone file browser — right inside the left panel (like "File browser" in MPE).</summary>
    public FileBrowserViewModel Files { get; }

    /// <summary>Connected phones to choose from (as in MyPhoneExplorer).</summary>
    public ObservableCollection<DeviceChoice> Devices { get; } = new();

    [ObservableProperty]
    private DeviceChoice? _selectedDevice;

    [ObservableProperty]
    private bool _isDeviceListLoading;

    /// <summary>Month rows in the calendar (like the "Month" view in MyPhoneExplorer).</summary>
    public ObservableCollection<CalendarWeekRow> CalendarWeeks { get; } = new();

    private readonly FilteredRows<Contact> _contacts = new();
    public ObservableCollection<Contact> Contacts => _contacts;

    private readonly FilteredRows<CallLogEntry> _calls = new();
    public ObservableCollection<CallLogEntry> Calls => _calls;

    private readonly FilteredRows<SmsMessage> _messages = new();
    public ObservableCollection<SmsMessage> Messages => _messages;

    private readonly FilteredRows<Bookmark> _bookmarks = new();
    public ObservableCollection<Bookmark> Bookmarks => _bookmarks;

    private readonly FilteredRows<CalendarEvent> _events = new();
    public ObservableCollection<CalendarEvent> Events => _events;

    public ObservableCollection<SidebarGroup> SidebarGroups { get; } = new();

    public Skins.SkinManager Skins { get; }

    /// <summary>Appearance skins — the captions follow the interface language.</summary>
    public ObservableCollection<SkinOption> SkinOptions { get; } = new();

    /// <summary>Colour schemes (system / light / dark) — the captions follow the interface language.</summary>
    public ObservableCollection<FlavourOption> FlavourOptions { get; } = new();

    [ObservableProperty]
    private SkinOption? _selectedSkin;

    [ObservableProperty]
    private FlavourOption? _selectedFlavour;

    [ObservableProperty]
    private SidebarItem? _activeSidebarItem;

    [ObservableProperty]
    private DataModule _activeModule = DataModule.Contacts;

    [ObservableProperty]
    private Contact? _selectedContact;

    [ObservableProperty]
    private CallLogEntry? _selectedCall;

    [ObservableProperty]
    private SmsMessage? _selectedMessage;

    [ObservableProperty]
    private Bookmark? _selectedBookmark;

    [ObservableProperty]
    private CalendarEvent? _selectedEvent;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    private string _connectionText = string.Empty;

    [ObservableProperty]
    private string _deviceSummary = string.Empty;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private string _itemCountText = string.Empty;

    [ObservableProperty]
    private string _lastCommand = string.Empty;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private bool _isProgressVisible;

    [ObservableProperty]
    private bool _isSidebarVisible = true;

    [ObservableProperty]
    private bool _isStatusBarVisible = true;

    [ObservableProperty]
    private string _activeModuleTitle = string.Empty;

    /// <summary>Interface font size from settings.</summary>
    [ObservableProperty]
    private double _uiFontSize = 13;

    /// <summary>Table row height from settings.</summary>
    [ObservableProperty]
    private double _rowHeight = 26;

    /// <summary>Show the last shell command in the status bar (verbose mode).</summary>
    [ObservableProperty]
    private bool _showVerboseCommand;

    /// <summary>Show the calendar as a month grid (otherwise as a list).</summary>
    [ObservableProperty]
    private bool _isCalendarMonthView = true;

    [ObservableProperty]
    private string _calendarMonthTitle = string.Empty;

    private DateTime _calendarMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public bool IsDisconnected => !IsConnected;

    public bool IsContactsModule => ActiveModule == DataModule.Contacts;

    public bool IsCallsModule => ActiveModule == DataModule.Calls;

    public bool IsMessagesModule => ActiveModule == DataModule.Messages;

    public bool IsBookmarksModule => ActiveModule == DataModule.Bookmarks;

    public bool IsEventsModule => ActiveModule == DataModule.Events;

    public bool IsFilesModule => ActiveModule == DataModule.Files;

    /// <summary>The data module is active (contacts, calls, messages, bookmarks, events).</summary>
    public bool IsDataModule => ActiveModule != DataModule.Files;

    /// <summary>Calendar as a month grid.</summary>
    public bool IsCalendarMonthVisible => IsEventsModule && IsCalendarMonthView;

    /// <summary>Calendar as an event list.</summary>
    public bool IsCalendarListVisible => IsEventsModule && !IsCalendarMonthView;

    /// <summary>Weekday headers: Monday — Sunday.</summary>
    public IReadOnlyList<string> CalendarWeekdayHeaders => new[]
    {
        Loc.T("Пн"), Loc.T("Вт"), Loc.T("Ср"), Loc.T("Чт"), Loc.T("Пт"), Loc.T("Сб"), Loc.T("Вс")
    };

    partial void OnIsBusyChanged(bool value) => NotifyDeviceCommandsChanged();

    partial void OnActiveModuleChanged(DataModule value)
    {
        OnPropertyChanged(nameof(IsContactsModule));
        OnPropertyChanged(nameof(IsCallsModule));
        OnPropertyChanged(nameof(IsMessagesModule));
        OnPropertyChanged(nameof(IsBookmarksModule));
        OnPropertyChanged(nameof(IsEventsModule));
        OnPropertyChanged(nameof(IsFilesModule));
        OnPropertyChanged(nameof(IsDataModule));
        OnPropertyChanged(nameof(IsCalendarMonthVisible));
        OnPropertyChanged(nameof(IsCalendarListVisible));
        OnPropertyChanged(nameof(ShowEmptyState));
        DeleteCommand.NotifyCanExecuteChanged();
        EditContactCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedSkinChanged(SkinOption? value)
    {
        if (value is null || _suppressAppearancePersist)
        {
            return;
        }

        var settings = _services.Settings;
        settings.Appearance.SkinId = value.Id;
        _services.ApplySettings(settings);
        StatusText = Loc.T("Скин: {0}", value.Name);
    }

    partial void OnSelectedFlavourChanged(FlavourOption? value)
    {
        if (value is null || _suppressAppearancePersist)
        {
            return;
        }

        var settings = _services.Settings;
        settings.Appearance.Flavour = value.Value;
        _services.ApplySettings(settings);
        StatusText = Loc.T("Схема: {0}", value.Name);
    }

    partial void OnSearchTextChanged(string value)
    {
        _pendingSearch?.Cancel();
        _ = ApplySearchAfterDelayAsync();
    }

    private async Task ApplySearchAfterDelayAsync()
    {
        using var search = new CancellationTokenSource();
        _pendingSearch = search;
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200), search.Token);
            if (ReferenceEquals(_pendingSearch, search))
            {
                _pendingSearch = null;
                ApplyFilters();
            }
        }
        catch (OperationCanceledException) when (search.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// The user chose another phone — remember the serial number and reconnect,
    /// so all further requests go to it.
    /// </summary>
    partial void OnSelectedDeviceChanged(DeviceChoice? value)
    {
        if (value is null || _suppressDeviceSelection)
        {
            return;
        }

        var settings = _services.Settings;
        if (string.Equals(settings.Connection.DeviceSerial, value.Serial, StringComparison.Ordinal))
        {
            return;
        }

        settings.Connection.DeviceSerial = value.Serial;
        _services.ApplySettings(settings);
        StatusText = Loc.T("Выбран телефон: {0}", value.Label);

        // Already connected to another phone — reconnect to the selected one.
        if (_session.State == ConnectionState.Connected || _session.State == ConnectionState.Connecting)
        {
            _ = ReconnectToSelectedDeviceAsync();
        }
    }

    /// <summary>
    /// From this number of contacts an import goes through the phone's contacts application
    /// (one vCard file) instead of one shell command per field: it is correct and much faster.
    /// </summary>
    private const int VCardBatchThreshold = 20;

    private bool _suppressDeviceSelection;

    /// <summary>Skins/schemes are being rebuilt for a language switch — do not persist the selection.</summary>
    private bool _suppressAppearancePersist;

    private async Task ReconnectToSelectedDeviceAsync()
    {
        if (IsBusy)
        {
            return;
        }

        await Task.Run(() => _session.DisconnectAsync()).ConfigureAwait(true);
        UpdateConnectionUi();
        await ConnectAsync().ConfigureAwait(true);
    }

    /// <summary>Refreshes the list of connected phones (the button next to the device selector).</summary>
    [RelayCommand]
    private async Task RefreshDevicesAsync()
    {
        if (IsDeviceListLoading)
        {
            return;
        }

        IsDeviceListLoading = true;
        try
        {
            var settings = _services.Settings;
            var found = settings.Connection.Mode == ConnectionMode.Demo
                ? new List<(string Serial, string State, string? Model)>
                {
                    ("demo", "Online", Loc.T("Демонстрационный телефон"))
                }
                : (await Task.Run(() => AdbShellTransport.ListDevicesAsync(
                        settings.Connection.AdbPath,
                        KnownWifiDevices.Parse(settings.Connection.KnownWifiDevices)))
                    .ConfigureAwait(true)).ToList();

            // Wi-Fi phones that answered are remembered: adb forgets them as soon as they leave the
            // network, and this list is what brings them back on the next refresh.
            var known = settings.Connection.KnownWifiDevices;
            foreach (var device in found.Where(item => item.Serial.Contains(':', StringComparison.Ordinal)))
            {
                known = KnownWifiDevices.Add(known, device.Serial);
            }

            if (!string.Equals(known, settings.Connection.KnownWifiDevices, StringComparison.Ordinal))
            {
                settings.Connection.KnownWifiDevices = known;
                _services.ApplySettings(settings);
            }

            if (settings.Connection.Mode == ConnectionMode.Wifi
                && !string.IsNullOrWhiteSpace(settings.Connection.WifiHost))
            {
                var wifiSerial = $"{settings.Connection.WifiHost}:{settings.Connection.WifiPort}";
                if (!found.Any(d => d.Serial == wifiSerial))
                {
                    found.Add((wifiSerial, "Offline", null));
                }
            }

            _suppressDeviceSelection = true;
            Devices.Clear();
            foreach (var device in found)
            {
                Devices.Add(new DeviceChoice(device.Serial, device.Model, device.State));
            }

            var current = settings.Connection.DeviceSerial;
            SelectedDevice = Devices.FirstOrDefault(d => d.Serial == current)
                             ?? Devices.FirstOrDefault(d => d.IsOnline)
                             ?? Devices.FirstOrDefault();
            _suppressDeviceSelection = false;

            StatusText = Devices.Count == 0
                ? Loc.T("Телефоны не найдены — проверьте кабель и отладку по USB")
                : Loc.T("Найдено устройств: {0}", Devices.Count);
        }
        catch (Exception ex)
        {
            _suppressDeviceSelection = false;
            StatusText = Loc.T("Не удалось получить список устройств: {0}", ex.Message);
        }
        finally
        {
            IsDeviceListLoading = false;
        }
    }

    // -------------------------------------------------------------- lifecycle --

    /// <summary>
    /// Connection watchdog: every 15 seconds it sends a harmless
    /// command to the phone. If the phone was disconnected (cable unplugged, left the Wi-Fi),
    /// the application shows it right away and the contacts stay on screen.
    /// </summary>
    private void StartWatchdog()
    {
        _watchdog ??= new Avalonia.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(15)
        };

        _watchdog.Tick -= OnWatchdogTick;
        _watchdog.Tick += OnWatchdogTick;
        _watchdog.Start();
    }

    private async void OnWatchdogTick(object? sender, EventArgs e)
    {
        if (_isWatchdogBusy)
        {
            return;
        }

        _isWatchdogBusy = true;
        try
        {
            if (IsBusy)
            {
                return;
            }

            // Phone not connected — with auto-connect enabled, try to restore the link
            // so the "Refresh" and "Synchronize" buttons become active again.
            if (!IsConnected)
            {
                if (!_services.Settings.Connection.AutoConnect || _session.State == ConnectionState.Connecting)
                {
                    return;
                }

                var restored = await _session.ConnectAsync(_services.Settings.Connection).ConfigureAwait(true);
                UpdateConnectionUi();

                if (restored)
                {
                    StatusText = Loc.T("Подключено");
                    await RefreshAsync().ConfigureAwait(true);
                }

                return;
            }

            if (_session.Transport is not { } transport)
            {
                return;
            }

            var result = await transport.ExecuteAsync("echo mpe-ping").ConfigureAwait(true);
            if (!result.Success || !result.Output.Contains("mpe-ping", StringComparison.Ordinal))
            {
                await HandleConnectionLostAsync();
            }
        }
        catch (Exception)
        {
            await HandleConnectionLostAsync();
        }
        finally
        {
            _isWatchdogBusy = false;
        }
    }

    /// <summary>Refreshes the availability of all device-dependent commands.</summary>
    private void NotifyDeviceCommandsChanged()
    {
        AddContactCommand.NotifyCanExecuteChanged();
        EditContactCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
        SyncCommand.NotifyCanExecuteChanged();
        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        OpenContactCardCommand.NotifyCanExecuteChanged();
        SendSmsCommand.NotifyCanExecuteChanged();
        DialContactCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Connects to the selected phone from the list of connected ones.</summary>
    public async Task ConnectToDeviceAsync(DeviceChoice? device)
    {
        if (device is null)
        {
            return;
        }

        var settings = _services.Settings;
        settings.Connection.DeviceSerial = device.Serial;
        _services.ApplySettings(settings);

        _suppressDeviceSelection = true;
        SelectedDevice = device;
        _suppressDeviceSelection = false;

        if (_session.State is ConnectionState.Connected or ConnectionState.Connecting)
        {
            await ReconnectToSelectedDeviceAsync().ConfigureAwait(true);
        }
        else if (ConnectCommand.CanExecute(null))
        {
            await ConnectCommand.ExecuteAsync(null).ConfigureAwait(true);
        }
    }

    /// <summary>The phone disappeared: show the state and, when enabled, try to reconnect.</summary>
    private async Task HandleConnectionLostAsync()
    {
        if (!IsConnected)
        {
            return;
        }

        await _session.DisconnectAsync().ConfigureAwait(true);
        UpdateConnectionUi();
        StatusText = _allContacts.Count > 0
            ? Loc.T("Соединение потеряно — показаны последние загруженные данные")
            : Loc.T("Соединение потеряно");

        if (_services.Settings.Connection.ReconnectOnDrop)
        {
            StatusText += " · " + Loc.T("Переподключение…");
            var restored = await _session.ConnectAsync(_services.Settings.Connection).ConfigureAwait(true);
            UpdateConnectionUi();

            if (restored)
            {
                StatusText = Loc.T("Подключено");
                await RefreshAsync().ConfigureAwait(true);
            }
        }
    }

    /// <summary>Called at application start.</summary>
    public async Task StartupAsync()
    {
        StartWatchdog();
        StatusText = Loc.T("Готово к работе");
        if (_services.Settings.Connection.AutoConnect)
        {
            await ConnectAsync().ConfigureAwait(true);
        }
    }

    // ------------------------------------------------------------ connection --

    /// <summary>
    /// Checks that the adb executable is available and offers to download Android SDK
    /// Platform-Tools when it is not (they cannot be shipped with the application).
    /// </summary>
    private async Task EnsureAdbAsync(IProgress<ProgressReport> progress)
    {
        var settings = _services.Settings;
        if (settings.Connection.Mode == ConnectionMode.Demo)
        {
            return;
        }

        if (AdbLocator.Resolve(settings.Connection.AdbPath) is not null)
        {
            return;
        }

        var question = Loc.T("ADB (файл {0}) не найден. Скачать Android SDK Platform-Tools автоматически? Архив около {1} МБ, он загружается с официального сайта Google и распаковывается в папку приложения.",
            AdbLocator.ExecutableName, PlatformToolsInstaller.ApproximateMegabytes.ToString("0"));

        if (!await _services.Dialogs.ConfirmAsync(Loc.T("adb не найден"), question,
                Loc.T("Скачать"), Loc.T("Отмена")).ConfigureAwait(true))
        {
            return;
        }

        StatusText = Loc.T("Загрузка platform-tools…");
        IsProgressVisible = true;

        var downloadProgress = new Progress<double>(percent =>
        {
            ProgressValue = percent;
            StatusText = Loc.T("Загрузка platform-tools: {0} %", percent.ToString("0"));
            progress.Report(new ProgressReport(StatusText, percent));
        });

        var downloaded = await PlatformToolsInstaller
            .EnsureAsync(progress: downloadProgress)
            .ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(downloaded))
        {
            StatusText = Loc.T("Не удалось скачать platform-tools");
            await _services.Dialogs.ShowErrorAsync(Loc.T("platform-tools"),
                Loc.T("Не удалось скачать архив. Проверьте подключение к интернету или укажите путь к adb вручную в Настройках → Соединение.")
                ).ConfigureAwait(true);
            return;
        }

        settings.Connection.AdbPath = downloaded;
        _services.ApplySettings(settings);
        StatusText = Loc.T("platform-tools установлены: {0}", downloaded);
    }

    [RelayCommand]
    private async Task ConnectAsync()
    {
        if (IsBusy)
        {
            return;
        }

        using var connectOperation = new CancellationTokenSource();
        _connectOperation = connectOperation;

        var refreshOnConnect = false;
        IsBusy = true;
        IsProgressVisible = true;
        ProgressValue = 10;
        StatusText = Loc.T("Подключение к телефону…");

        try
        {
            var progress = new Progress<ProgressReport>(report =>
            {
                // The operation already finished — a late report does not overwrite the final status.
                if (!IsBusy)
                {
                    return;
                }

                StatusText = report.Message;
                if (report.Percent is { } percent)
                {
                    ProgressValue = percent;
                }
            });

            // adb itself can be missing (a fresh Windows install has no platform-tools):
            // offer to download it instead of failing with a library error.
            await EnsureAdbAsync(progress).ConfigureAwait(true);

            var ok = await _session
                .ConnectAsync(_services.Settings.Connection, progress, connectOperation.Token)
                .ConfigureAwait(true);
            if (!ok)
            {
                StatusText = Loc.T("Ошибка подключения");
                await _services.Dialogs.ShowErrorAsync(Loc.T("Подключение не удалось"),
                    _session.LastError ?? Loc.T("Неизвестная ошибка ADB.")).ConfigureAwait(true);
                return;
            }

            UpdateConnectionUi();
            StatusText = Loc.T("Подключено");

            // A stale device entry (a phone that lost Wi-Fi) is skipped automatically: tell the
            // user which phone is actually in use and remember it for the next launch.
            if (_session.Transport is AdbShellTransport { LastNotice: { } notice } liveTransport)
            {
                StatusText = notice;

                var connectedSettings = _services.Settings;
                if (!string.IsNullOrWhiteSpace(liveTransport.Serial))
                {
                    connectedSettings.Connection.DeviceSerial = liveTransport.Serial;

                    var separator = liveTransport.Serial.LastIndexOf(':');
                    if (separator > 0 && int.TryParse(liveTransport.Serial[(separator + 1)..], out var livePort))
                    {
                        connectedSettings.Connection.WifiHost = liveTransport.Serial[..separator];
                        connectedSettings.Connection.WifiPort = livePort;
                        connectedSettings.Connection.KnownWifiDevices =
                            KnownWifiDevices.Add(connectedSettings.Connection.KnownWifiDevices, liveTransport.Serial);
                    }

                    _services.ApplySettings(connectedSettings);
                }
            }

            // Keep the phone list up to date: the user may switch to another one.
            if (Devices.Count == 0)
            {
                await RefreshDevicesAsync().ConfigureAwait(true);
            }

            // Remember the current log entries so only new ones are reported.
            if (_session.Events is { } monitor)
            {
                _ = monitor.StartAsync();
            }

            refreshOnConnect = _services.Settings.Behaviour.RefreshOnConnect;
        }
        catch (OperationCanceledException) when (connectOperation.IsCancellationRequested)
        {
            // The user pressed "Stop": the window never freezes, the attempt is simply abandoned.
            StatusText = Loc.T("Подключение отменено");
            UpdateConnectionUi();
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Ошибка подключения");
            await _services.Dialogs.ShowErrorAsync(Loc.T("Ошибка подключения"), ex.Message).ConfigureAwait(true);
        }
        finally
        {
            _connectOperation = null;
            IsBusy = false;
            IsProgressVisible = false;
            ProgressValue = 0;
            ConnectCommand.NotifyCanExecuteChanged();
            DisconnectCommand.NotifyCanExecuteChanged();
            StopOperationCommand.NotifyCanExecuteChanged();
        }

        if (refreshOnConnect)
        {
            await RefreshAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task DisconnectAsync()
    {
        await _session.DisconnectAsync().ConfigureAwait(true);

        // The data is not cleared: the user must see the last loaded list,
        // even when the phone is disconnected (only editing becomes unavailable).
        IsConnected = false;
        UpdateConnectionUi();

        StatusText = _allContacts.Count > 0
            ? Loc.T("Соединение закрыто — показаны последние загруженные данные")
            : Loc.T("Соединение закрыто");

        ItemCountText = CurrentCountText;
        OnPropertyChanged(nameof(HasCachedData));
        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        AddContactCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        EditContactCommand.NotifyCanExecuteChanged();
        SyncCommand.NotifyCanExecuteChanged();
    }

    /// <summary>There is data loaded earlier (e.g. before the phone was disconnected).</summary>
    public bool HasCachedData => !IsConnected && _allContacts.Count > 0;

    /// <summary>Show the "no phone" placeholder only when there really is no data.</summary>
    public bool ShowEmptyState => !IsConnected && _allContacts.Count == 0 && ActiveModule != DataModule.Files;

    private void OnSessionStateChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(UpdateConnectionUi);

    private void OnConnectionLost(object? sender, string message) =>
        Dispatcher.UIThread.Post(() =>
        {
            UpdateConnectionUi();
            StatusText = Loc.T("Соединение потеряно: {0}", message);
        });

    private void OnCommandLogged(object? sender, string command) =>
        Dispatcher.UIThread.Post(() => LastCommand = command);

    private void UpdateConnectionUi()
    {
        // Session events may come from a background ADB thread — UI is changed in the dispatcher only.
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(UpdateConnectionUi);
            return;
        }

        IsConnected = _session.State == ConnectionState.Connected;
        OnPropertyChanged(nameof(HasCachedData));
        OnPropertyChanged(nameof(ShowEmptyState));

        if (IsConnected && _session.Transport is { } transport)
        {
            var kind = transport.Kind switch
            {
                ConnectionKind.Usb => "USB",
                ConnectionKind.TcpIp => "Wi-Fi",
                _ => Loc.T("демо")
            };

            ConnectionText = Loc.T("Телефон подключён: {0} · ADB ({1})", transport.DisplayName, kind);
            var info = _session.LastDeviceInfo;
            DeviceSummary = info is null
                ? transport.DisplayName
                : $"{transport.DisplayName} · {info.ConnectionSummary}";
        }
        else
        {
            ConnectionText = _session.State == ConnectionState.Failed
                ? Loc.T("Ошибка соединения — проверьте ADB")
                : Loc.T("Телефон не подключён");
            DeviceSummary = Loc.T("Нет соединения");
        }

        OnPropertyChanged(nameof(IsDisconnected));
        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        AddContactCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
        SyncCommand.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ data --

    /// <summary>
    /// Full synchronization: re-reads contacts, groups, calls,
    /// messages, bookmarks and the calendar from the phone. Available only with a connected phone.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUseDevice))]
    private Task SyncAsync() => RunReadOperationAsync(SyncCoreAsync);

    private async Task SyncCoreAsync(CancellationToken cancellationToken)
    {
        if (_session.Contacts is null)
        {
            return;
        }

        var syncStarted = Environment.TickCount64;
        DiagnosticsLog.Mark("синхронизация: начало");

        ProgressValue = 3;
        StatusText = Loc.T("Синхронизация с телефоном…");

        try
        {
            var progress = new Progress<ProgressReport>(report =>
            {
                if (_readOperation?.Token != cancellationToken || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                StatusText = report.Message;
                if (report.Percent is { } percent)
                {
                    ProgressValue = Math.Clamp(percent, 3, 100) * 0.9;
                }
            });

            var failures = new List<string>();

            async Task SyncSectionAsync(string title, Func<Task> action)
            {
                StatusText = title;
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await action().ConfigureAwait(true);
                    cancellationToken.ThrowIfCancellationRequested();
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    failures.Add(title + " — " + ex.Message);
                }
            }

            await SyncSectionAsync(Loc.T("Синхронизация: контакты…"), async () =>
            {
                _allContacts = (await _session.Contacts
                        .GetContactsAsync(progress, cancellationToken,
                            includeAppContacts: _services.Settings.Behaviour.ShowAppContacts,
                            onPartial: OnContactsPartial)
                        .ConfigureAwait(true))
                    .ToList();

                _groups = (await _session.Contacts.GetGroupsAsync(cancellationToken: cancellationToken).ConfigureAwait(true)).ToList();
                _accounts = BuildAccountList(_allContacts);
            }).ConfigureAwait(true);

            ProgressValue = 60;
            await SyncSectionAsync(Loc.T("Синхронизация: журнал вызовов…"), async () =>
            {
                _allCalls = (await _session.CallLog!.GetCallsAsync(cancellationToken: cancellationToken).ConfigureAwait(true)).ToList();
            }).ConfigureAwait(true);

            ProgressValue = 72;
            await SyncSectionAsync(Loc.T("Синхронизация: сообщения…"), async () =>
            {
                _allMessages = (await _session.Messages!.GetMessagesAsync(cancellationToken: cancellationToken).ConfigureAwait(true)).ToList();
                ApplyMessageContactNames();
            }).ConfigureAwait(true);

            ProgressValue = 84;
            await SyncSectionAsync(Loc.T("Синхронизация: закладки…"), async () =>
            {
                _allBookmarks = (await _session.Bookmarks!.GetBookmarksAsync(cancellationToken: cancellationToken).ConfigureAwait(true)).ToList();
            }).ConfigureAwait(true);

            ProgressValue = 94;
            await SyncSectionAsync(Loc.T("Синхронизация: календарь…"), async () =>
            {
                _allEvents = (await _session.Organizer!.GetEventsAsync(cancellationToken: cancellationToken).ConfigureAwait(true)).ToList();
            }).ConfigureAwait(true);

            ApplyFilters();
            UpdateCounts();

            ProgressValue = 100;
            DiagnosticsLog.Mark("синхронизация: конец", $"{Environment.TickCount64 - syncStarted} мс");
            StatusText = Loc.T("Синхронизировано: контактов {0}, вызовов {1}, сообщений {2}, событий {3}",
                _allContacts.Count, _allCalls.Count, _allMessages.Count, _allEvents.Count);

            if (failures.Count > 0)
            {
                StatusText = Loc.T("Синхронизация завершена частично: не удалось прочитать {0} из 5 разделов",
                    failures.Count);
                await _services.Dialogs.ShowMessageAsync(
                    Loc.T("Синхронизация завершена частично"),
                    string.Join("\n", failures)).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            StatusText = Loc.T("Ошибка синхронизации");
            await _services.Dialogs.ShowErrorAsync(Loc.T("Ошибка синхронизации"), ex.Message).ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanUseDevice))]
    private Task RefreshAsync() => RunReadOperationAsync(RefreshCoreAsync);

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        var contactsService = _session.Contacts;
        if (contactsService is null)
        {
            return;
        }

        var refreshStarted = Environment.TickCount64;
        DiagnosticsLog.Mark("чтение данных: начало", ActiveModule.ToString());

        ProgressValue = 5;
        StatusText = Loc.T("Чтение данных с телефона…");

        try
        {
            var progress = new Progress<ProgressReport>(report =>
            {
                // The operation already finished — a late report does not overwrite the final status.
                if (_readOperation?.Token != cancellationToken || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                StatusText = report.Message;
                if (report.Percent is { } percent)
                {
                    ProgressValue = percent;
                }
            });

            switch (ActiveModule)
            {
                case DataModule.Contacts:
                    _allContacts = (await contactsService
                            .GetContactsAsync(progress, cancellationToken,
                                includeAppContacts: _services.Settings.Behaviour.ShowAppContacts,
                                onPartial: OnContactsPartial)
                            .ConfigureAwait(true))
                        .ToList();
                    _groups = (await contactsService.GetGroupsAsync(cancellationToken: cancellationToken).ConfigureAwait(true)).ToList();
                    _accounts = BuildAccountList(_allContacts);
                    ApplyFilters();
                    break;

                case DataModule.Calls:
                    _allCalls = (await _session.CallLog!.GetCallsAsync(cancellationToken: cancellationToken).ConfigureAwait(true)).ToList();
                    ApplyFilters();
                    break;

                case DataModule.Messages:
                    _allMessages = (await _session.Messages!.GetMessagesAsync(cancellationToken: cancellationToken).ConfigureAwait(true)).ToList();
                    ApplyMessageContactNames();
                    ApplyFilters();
                    break;

                case DataModule.Bookmarks:
                    _allBookmarks = (await _session.Bookmarks!.GetBookmarksAsync(cancellationToken: cancellationToken).ConfigureAwait(true)).ToList();
                    ApplyFilters();
                    break;

                case DataModule.Events:
                    _allEvents = (await _session.Organizer!.GetEventsAsync(cancellationToken: cancellationToken).ConfigureAwait(true)).ToList();
                    ApplyFilters();
                    RebuildCalendar();
                    break;

                case DataModule.Files:
                    await Files.LoadAsync(cancellationToken).ConfigureAwait(true);
                    cancellationToken.ThrowIfCancellationRequested();
                    StatusText = Files.StatusText;
                    ItemCountText = Loc.T("Файлов и папок: {0}", Files.Entries.Count);
                    return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            UpdateCounts();

            // How long the read took — the user sees it right after the counters.
            var elapsedMs = Environment.TickCount64 - refreshStarted;
            StatusText = Loc.T("Загружено: {0} · за {1} с", CurrentCountText, FormatElapsed(elapsedMs));

            DiagnosticsLog.Mark("чтение данных: конец",
                $"{elapsedMs} мс, на экране: {Contacts.Count} из {_allContacts.Count}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            StatusText = Loc.T("Ошибка чтения");
            await _services.Dialogs.ShowErrorAsync(Loc.T("Ошибка чтения данных"), ex.Message).ConfigureAwait(true);
        }
    }

    /// <summary>Readable duration: one decimal below ten seconds, whole seconds above.</summary>
    public static string FormatElapsed(long milliseconds) =>
        milliseconds < 10_000
            ? (milliseconds / 1000.0).ToString("0.0", CultureInfo.CurrentCulture)
            : Math.Round(milliseconds / 1000.0).ToString("0", CultureInfo.CurrentCulture);

    /// <summary>Stops the current read or synchronization.</summary>
    [RelayCommand(CanExecute = nameof(CanStopOperation))]
    private void StopOperation()
    {
        if (_readOperation is null && _connectOperation is null)
        {
            return;
        }

        _operationStoppedByUser = true;
        _readOperation?.Cancel();
        _connectOperation?.Cancel();
    }

    private bool CanStopOperation() => _readOperation is not null || _connectOperation is not null;

    private async Task RunReadOperationAsync(Func<CancellationToken, Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        using var operation = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        _readOperation = operation;
        _operationStoppedByUser = false;
        IsBusy = true;
        IsProgressVisible = true;
        StopOperationCommand.NotifyCanExecuteChanged();

        try
        {
            await action(operation.Token);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            StatusText = _operationStoppedByUser
                ? Loc.T("Операция остановлена")
                : Loc.T("Операция заняла слишком много времени и была прервана");
        }
        finally
        {
            _readOperation = null;
            IsProgressVisible = false;
            ProgressValue = 0;
            IsBusy = false;
            StopOperationCommand.NotifyCanExecuteChanged();
        }

        if (_refreshSelectedModule)
        {
            _refreshSelectedModule = false;
            if (CanUseDevice())
            {
                await RefreshAsync().ConfigureAwait(true);
            }
        }
    }

    /// <summary>
    /// Another portion of contacts arrived during the read: show it right away without waiting
    /// for the whole load (it is read from a background thread — hence the dispatcher).
    /// </summary>
    private void OnContactsPartial(IReadOnlyList<Contact> partial)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (ActiveModule != DataModule.Contacts || _readOperation is { IsCancellationRequested: true })
            {
                return;
            }

            _allContacts = partial.ToList();
            ApplyFilters();
            UpdateCounts();
            DiagnosticsLog.Mark("контакты: порция", $"на экране {Contacts.Count} из {_allContacts.Count}");
        });
    }

    /// <summary>Fills contact names into the SMS list (searching by number alone is not enough).</summary>
    private void ApplyMessageContactNames()
    {
        if (_allMessages.Count == 0)
        {
            return;
        }

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var contact in _allContacts)
        {
            foreach (var phone in contact.Phones)
            {
                var digits = ContactsService.NormalizePhone(phone.Number);
                if (digits.Length > 0)
                {
                    map[digits] = contact.EffectiveDisplayName;
                }
            }
        }

        foreach (var message in _allMessages)
        {
            var digits = ContactsService.NormalizePhone(message.Address);
            message.ContactName = digits.Length > 0 && map.TryGetValue(digits, out var name)
                ? name
                : null;
        }
    }

    private bool CanUseDevice() => _session.State == ConnectionState.Connected && !IsBusy;

    private string CurrentCountText => ActiveModule switch
    {
        DataModule.Contacts => Loc.T("{0} из {1} контактов", Contacts.Count, _allContacts.Count),
        DataModule.Calls => Loc.T("{0} из {1} вызовов", Calls.Count, _allCalls.Count),
        DataModule.Messages => Loc.T("{0} из {1} сообщений", Messages.Count, _allMessages.Count),
        DataModule.Bookmarks => Loc.T("{0} из {1} закладок", Bookmarks.Count, _allBookmarks.Count),
        _ => Loc.T("{0} из {1} событий", Events.Count, _allEvents.Count)
    };

    private static List<ContactAccount> BuildAccountList(IEnumerable<Contact> contacts) =>
        contacts
            .Select(c => new ContactAccount(c.AccountName, c.AccountType))
            .Distinct()
            .ToList();

    // --------------------------------------------------------------- filtering --

    private void ApplyFilters()
    {
        var pendingSearch = _pendingSearch;
        _pendingSearch = null;
        pendingSearch?.Cancel();
        var query = SearchText.Trim();

        switch (ActiveModule)
        {
            case DataModule.Contacts:
                var showStarred = ActiveSidebarItem?.Key == "contacts.starred";
                var filtered = _allContacts.AsEnumerable();

                if (!_services.Settings.Behaviour.ShowUnnamed)
                {
                    filtered = filtered.Where(c => c.EffectiveDisplayName.Length > 0);
                }

                if (showStarred)
                {
                    filtered = filtered.Where(c => c.Starred);
                }

                if (query.Length > 0)
                {
                    filtered = filtered.Where(c => MatchesContact(c, query));
                }

                var sorted = _services.Settings.Behaviour.SortByLastName
                    ? filtered.OrderBy(c => c.SortName, StringComparer.CurrentCultureIgnoreCase)
                    : filtered.OrderBy(c => c.EffectiveDisplayName, StringComparer.CurrentCultureIgnoreCase);

                var selectedContact = SelectedContact;
                _contacts.ReplaceWith(sorted);
                SelectedContact = selectedContact is null
                    ? null
                    : Contacts.FirstOrDefault(item => item.RawContactId == selectedContact.RawContactId);
                break;

            case DataModule.Calls:
                var calls = ActiveSidebarItem?.Key switch
                {
                    "calls.incoming" => _allCalls.Where(c => c.Type == 1),
                    "calls.outgoing" => _allCalls.Where(c => c.Type == 2),
                    "calls.missed" => _allCalls.Where(c => c.Type == 3),
                    _ => _allCalls.AsEnumerable()
                };
                if (query.Length > 0)
                {
                    calls = calls.Where(c =>
                        (c.ContactDisplay ?? string.Empty).Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                        (c.Number ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase));
                }

                var selectedCall = SelectedCall;
                _calls.ReplaceWith(calls);
                SelectedCall = selectedCall is null
                    ? null
                    : Calls.FirstOrDefault(item => item.Id == selectedCall.Id);
                break;

            case DataModule.Messages:
                var messages = ActiveSidebarItem?.Key switch
                {
                    "messages.inbox" => _allMessages.Where(m => m.Type == 1),
                    "messages.sent" => _allMessages.Where(m => m.Type == 2),
                    _ => _allMessages.AsEnumerable()
                };

                if (query.Length > 0)
                {
                    messages = messages.Where(m =>
                        (m.Address ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        (m.ContactName ?? string.Empty).Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                        (m.Body ?? string.Empty).Contains(query, StringComparison.CurrentCultureIgnoreCase));
                }

                var selectedMessage = SelectedMessage;
                _messages.ReplaceWith(messages);
                SelectedMessage = selectedMessage is null
                    ? null
                    : Messages.FirstOrDefault(item => item.Id == selectedMessage.Id);
                break;

            case DataModule.Bookmarks:
                var bookmarks = _allBookmarks.AsEnumerable();
                if (query.Length > 0)
                {
                    bookmarks = bookmarks.Where(b =>
                        (b.Title ?? string.Empty).Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                        (b.Url ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase));
                }

                var selectedBookmark = SelectedBookmark;
                _bookmarks.ReplaceWith(bookmarks);
                SelectedBookmark = selectedBookmark is null
                    ? null
                    : Bookmarks.FirstOrDefault(item => item.Id == selectedBookmark.Id);
                break;

            case DataModule.Events:
                var events = _allEvents.AsEnumerable();
                if (query.Length > 0)
                {
                    events = events.Where(e =>
                        (e.Title ?? string.Empty).Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                        (e.Location ?? string.Empty).Contains(query, StringComparison.CurrentCultureIgnoreCase));
                }

                var selectedEvent = SelectedEvent;
                _events.ReplaceWith(events);
                SelectedEvent = selectedEvent is null
                    ? null
                    : Events.FirstOrDefault(item => item.Id == selectedEvent.Id);
                break;
        }

        UpdateCounts();
    }

    private static bool MatchesContact(Contact contact, string query)
    {
        if (contact.EffectiveDisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase))
        {
            return true;
        }

        if (contact.Organization?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true)
        {
            return true;
        }

        // Number search: compare digits only; if the query has no digits, the number is not checked
        // (otherwise an empty string "matches" any number).
        var digits = ContactsService.NormalizePhone(query);
        if (digits.Length > 0 &&
            contact.Phones.Any(p => ContactsService.NormalizePhone(p.Number)
                .Contains(digits, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return contact.Emails.Any(e => e.Address.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class FilteredRows<T> : ObservableCollection<T>
    {
        public void ReplaceWith(IEnumerable<T> rows)
        {
            var result = rows.ToList();
            CheckReentrancy();
            Items.Clear();
            foreach (var row in result)
            {
                Items.Add(row);
            }

            OnPropertyChanged(new(nameof(Count)));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
        }
    }

    private void UpdateCounts()
    {
        SetCount("contacts.all", _allContacts.Count);
        SetCount("contacts.starred", _allContacts.Count(c => c.Starred));
        SetCount("calls.all", _allCalls.Count);
        SetCount("calls.incoming", _allCalls.Count(c => c.Type == 1));
        SetCount("calls.outgoing", _allCalls.Count(c => c.Type == 2));
        SetCount("calls.missed", _allCalls.Count(c => c.Type == 3));
        SetCount("messages.all", _allMessages.Count);
        SetCount("messages.inbox", _allMessages.Count(m => m.Type == 1));
        SetCount("messages.sent", _allMessages.Count(m => m.Type == 2));
        SetCount("bookmarks.all", _allBookmarks.Count);
        SetCount("events.all", _allEvents.Count);

        ItemCountText = CurrentCountText;
        ActiveModuleTitle = ActiveSidebarItem?.Title ?? Loc.T("Данные");
    }

    private void SetCount(string key, int count)
    {
        var item = FindSidebarItem(key);
        if (item is not null)
        {
            item.Count = count;
        }
    }

    private SidebarItem? FindSidebarItem(string key) =>
        SidebarGroups.SelectMany(g => g.Items).FirstOrDefault(i => i.Key == key);

    // ------------------------------------------------------------------ CRUD --

    [RelayCommand(CanExecute = nameof(CanUseDevice))]
    private async Task AddContactAsync()
    {
        if (_session.Contacts is null)
        {
            return;
        }

        var account = await ResolveAccountAsync().ConfigureAwait(true);
        var contact = new Contact
        {
            AccountName = account.Name,
            AccountType = account.Type
        };

        var changed = await _windows.ShowContactEditorAsync(contact, isNew: true).ConfigureAwait(true);
        if (changed)
        {
            await RefreshAsync().ConfigureAwait(true);
            StatusText = Loc.T("Контакт создан");
        }
    }

    private async Task<ContactAccount> ResolveAccountAsync()
    {
        if (_accounts.Count > 0)
        {
            return _accounts[0];
        }

        if (_session.Contacts is null)
        {
            return new ContactAccount(null, null);
        }

        var resolved = await _session.Contacts.ResolveDefaultAccountAsync().ConfigureAwait(true);
        _accounts.Add(resolved);
        return resolved;
    }

    /// <summary>
    /// Opens the card of the selected contact (by a click in the list or from the menu)
    /// and performs the action the user chose.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanShowCard))]
    private async Task OpenContactCardAsync()
    {
        if (SelectedContact is null)
        {
            return;
        }

        var contact = SelectedContact.Clone();
        var action = await _windows.ShowContactCardAsync(contact).ConfigureAwait(true);

        switch (action)
        {
            case ContactCardAction.Edit:
                // The editor opens this window (the caller) — that way modal dialogs
                // are not nested into each other.
                var saved = await _windows.ShowContactEditorAsync(contact, isNew: false)
                    .ConfigureAwait(true);
                if (saved)
                {
                    // Only this contact is re-read from the phone, the rest of the list stays.
                    await ReloadContactInPlaceAsync(contact.RawContactId).ConfigureAwait(true);
                    StatusText = Loc.T("Контакт сохранён");
                }

                break;

            case ContactCardAction.SendSms:
                await _windows
                    .ShowSmsComposeAsync(contact.EffectiveDisplayName, contact.PrimaryMobile)
                    .ConfigureAwait(true);
                break;

            case ContactCardAction.Changed:
                // A photo or a field changed right in the card: one contact is enough to re-read.
                await ReloadContactInPlaceAsync(contact.RawContactId).ConfigureAwait(true);
                break;
        }
    }

    private bool CanShowCard() => SelectedContact is not null && !IsBusy;

    /// <summary>Call the selected contact (opens the dialer on the phone).</summary>
    [RelayCommand(CanExecute = nameof(CanDial))]
    private async Task DialContactAsync()
    {
        if (SelectedContact is null || _session.Calls is null)
        {
            return;
        }

        var number = SelectedContact.PrimaryMobile;
        if (string.IsNullOrWhiteSpace(number))
        {
            await _services.Dialogs.ShowMessageAsync(Loc.T("Позвонить"),
                Loc.T("У контакта нет номера телефона.")).ConfigureAwait(true);
            return;
        }

        try
        {
            var ok = await _session.Calls.DialAsync(number).ConfigureAwait(true);
            StatusText = ok
                ? Loc.T("Звонок на номер {0}", number)
                : Loc.T("Не удалось выполнить звонок");

            if (ok)
            {
                // Red tray icon + a window with the "Reset" button; it closes when the call ends.
                _services.Notifications.BeginOutgoingCall(number, SelectedContact.EffectiveDisplayName);
            }
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Не удалось выполнить звонок") + ": " + ex.Message;
        }
    }

    private bool CanDial() =>
        SelectedContact is not null && !IsBusy && _session.Calls is not null;

    /// <summary>Opens the "Write SMS" window for the selected contact.</summary>
    [RelayCommand(CanExecute = nameof(CanShowCard))]
    private async Task SendSmsAsync()
    {
        if (SelectedContact is null)
        {
            return;
        }

        var number = SelectedContact.PrimaryMobile;
        if (string.IsNullOrWhiteSpace(number))
        {
            await _services.Dialogs.ShowMessageAsync(Loc.T("Написать SMS"),
                Loc.T("У контакта нет номера телефона.")).ConfigureAwait(true);
            return;
        }

        await _windows.ShowSmsComposeAsync(SelectedContact.EffectiveDisplayName, number).ConfigureAwait(true);
    }

    /// <summary>Reply to the selected SMS: opens the message window with the number and a quote.</summary>
    [RelayCommand(CanExecute = nameof(CanReplyToMessage))]
    private async Task ReplyToMessageAsync()
    {
        if (SelectedMessage is null)
        {
            return;
        }

        var number = SelectedMessage.Address ?? string.Empty;
        var quoted = string.IsNullOrWhiteSpace(SelectedMessage.Body)
            ? string.Empty
            : string.Empty; // reply without a quote — that is more familiar for SMS

        await _windows.ShowSmsComposeAsync(number, number, quoted).ConfigureAwait(true);
    }

    private bool CanReplyToMessage() =>
        SelectedMessage is not null && !IsBusy && !string.IsNullOrWhiteSpace(SelectedMessage.Address);

    /// <summary>Delete the selected message (same as the "Delete" button of the SMS module).</summary>
    [RelayCommand(CanExecute = nameof(CanDeleteSelectedMessage))]
    private async Task DeleteMessageAsync()
    {
        if (SelectedMessage is null || _session.Messages is null)
        {
            return;
        }

        var confirmed = await _services.Dialogs.ConfirmAsync(
            Loc.T("Удаление"),
            Loc.T("Удалить сообщение от «{0}»?", SelectedMessage.Address),
            Loc.T("Удалить"),
            Loc.T("Отмена")).ConfigureAwait(true);

        if (!confirmed)
        {
            return;
        }

        try
        {
            await _session.Messages.DeleteMessageAsync(SelectedMessage.Id).ConfigureAwait(true);
            StatusText = Loc.T("Сообщение удалено");
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await _services.Dialogs.ShowErrorAsync(Loc.T("Не удалось удалить"), ex.Message).ConfigureAwait(true);
        }
    }

    private bool CanDeleteSelectedMessage() => SelectedMessage is not null && !IsBusy;

    partial void OnSelectedMessageChanged(SmsMessage? value)
    {
        DeleteCommand.NotifyCanExecuteChanged();
        DeleteMessageCommand.NotifyCanExecuteChanged();
        ReplyToMessageCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Copies the primary number of the selected contact to the clipboard.</summary>
    [RelayCommand]
    private void CopyPhone() => CopyToClipboardRequested?.Invoke(this, SelectedContact?.PrimaryMobile ?? string.Empty);

    /// <summary>Copies all data of the selected contact (fields separated by two line breaks).</summary>
    [RelayCommand]
    private void CopyContactData()
    {
        if (SelectedContact is null)
        {
            return;
        }

        CopyToClipboardRequested?.Invoke(this,
            ADBPhoneExplorer.Core.ImportExport.ContactTextFormatter.AllData(SelectedContact));
        StatusText = Loc.T("Данные контакта «{0}» скопированы", SelectedContact.EffectiveDisplayName);
    }

    /// <summary>Clipboard copy request (performed by the view).</summary>
    public event EventHandler<string>? CopyToClipboardRequested;

    /// <summary>Open the card on click (from settings).</summary>
    public bool OpenCardOnRowClick => _services.Settings.Behaviour.OpenCardOnRowClick;

    /// <summary>
    /// Importing contacts from dropped files (vCard/CSV).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUseDevice))]
    private async Task ImportFilesAsync(string[]? paths)
    {
        if (paths is null)
        {
            return;
        }

        var files = paths
            .Where(path => File.Exists(path))
            .Where(path => path.EndsWith(".vcf", StringComparison.OrdinalIgnoreCase) ||
                           path.EndsWith(".vcard", StringComparison.OrdinalIgnoreCase) ||
                           path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (files.Count == 0)
        {
            await _services.Dialogs.ShowMessageAsync(Loc.T("Импорт"),
                Loc.T("Поддерживаются файлы vCard (.vcf) и CSV (.csv).")).ConfigureAwait(true);
            return;
        }

        foreach (var file in files)
        {
            await ImportContactsFromFileAsync(file, askConfirmation: true).ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditContact))]
    private async Task EditContactAsync()
    {
        if (SelectedContact is null)
        {
            return;
        }

        var changed = await _windows.ShowContactEditorAsync(SelectedContact.Clone(), isNew: false).ConfigureAwait(true);
        if (changed)
        {
            // Only this contact is re-read: the whole list does not have to travel from the phone
            // (on a big address book that is minutes instead of a fraction of a second).
            await ReloadContactInPlaceAsync(SelectedContact.RawContactId).ConfigureAwait(true);
            StatusText = Loc.T("Контакт сохранён");
        }
    }

    private bool CanEditContact() => CanUseDevice() && IsContactsModule && SelectedContact is not null;

    partial void OnSelectedContactChanged(Contact? value)
    {
        // Every command that works on the selected contact has to be re-checked: without this the
        // "Delete" button stays disabled after a row is selected (it looked like a dead button).
        EditContactCommand.NotifyCanExecuteChanged();
        DialContactCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        OpenContactCardCommand.NotifyCanExecuteChanged();
        SendSmsCommand.NotifyCanExecuteChanged();
        CopyPhoneCommand.NotifyCanExecuteChanged();
        CopyContactDataCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        var confirmed = await _services.Dialogs.ConfirmAsync(
            Loc.T("Удаление"),
            BuildDeleteQuestion(),
            Loc.T("Удалить"),
            Loc.T("Отмена")).ConfigureAwait(true);

        if (!confirmed)
        {
            return;
        }

        try
        {
            switch (ActiveModule)
            {
                case DataModule.Contacts when SelectedContact is not null && _session.Contacts is not null:
                {
                    var deleted = SelectedContact;
                    await _session.Contacts.DeleteContactAsync(deleted).ConfigureAwait(true);

                    // The phone is already updated — remove the row locally, no full re-read.
                    RemoveContactInPlace(deleted);
                    StatusText = Loc.T("Удалён контакт: {0}", deleted.EffectiveDisplayName);
                    return;
                }

                case DataModule.Calls when SelectedCall is not null && _session.CallLog is not null:
                    await _session.CallLog.DeleteCallAsync(SelectedCall.Id).ConfigureAwait(true);
                    StatusText = Loc.T("Запись журнала вызовов удалена");
                    break;

                case DataModule.Messages when SelectedMessage is not null && _session.Messages is not null:
                    await _session.Messages.DeleteMessageAsync(SelectedMessage.Id).ConfigureAwait(true);
                    StatusText = Loc.T("Сообщение удалено");
                    break;

                default:
                    return;
            }

            await RefreshAsync().ConfigureAwait(true);
        }
        catch (DeviceCommandException ex)
        {
            await _services.Dialogs.ShowErrorAsync(Loc.T("Не удалось удалить"), ex.Message).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await _services.Dialogs.ShowErrorAsync(Loc.T("Не удалось удалить"), ex.Message).ConfigureAwait(true);
        }
    }

    private string BuildDeleteQuestion() => ActiveModule switch
    {
        DataModule.Contacts => Loc.T(
            "Удалить контакт «{0}» с телефона?\n\nДействие необратимо (запись удаляется из raw_contacts вместе со всеми полями).",
            SelectedContact?.EffectiveDisplayName),
        DataModule.Calls => Loc.T("Удалить запись журнала вызовов «{0}»?", SelectedCall?.ContactDisplay),
        DataModule.Messages => Loc.T("Удалить сообщение от «{0}»?", SelectedMessage?.Address),
        _ => Loc.T("Удалить выбранную запись?")
    };

    /// <summary>
    /// Re-reads a single contact from the phone and replaces it in the list (after saving).
    /// </summary>
    private async Task ReloadContactInPlaceAsync(long rawContactId)
    {
        if (_session.Contacts is null)
        {
            return;
        }

        var index = _allContacts.FindIndex(contact => contact.RawContactId == rawContactId);
        if (index < 0)
        {
            return;
        }

        try
        {
            var fresh = await _session.Contacts.GetContactAsync(rawContactId).ConfigureAwait(true);
            if (fresh is null)
            {
                return;
            }

            _allContacts[index] = fresh;
            _accounts = BuildAccountList(_allContacts);
            ApplyFilters();
            UpdateCounts();

            SelectedContact = Contacts.FirstOrDefault(contact => contact.RawContactId == rawContactId);
        }
        catch (Exception ex)
        {
            // The contact was saved on the phone; the list simply keeps the old copy.
            StatusText = Loc.T("Контакт сохранён, но список не удалось обновить: {0}", ex.Message);
        }
    }

    /// <summary>Removes a deleted contact from the local lists (no re-read of the phone).</summary>
    private void RemoveContactInPlace(Contact contact)
    {
        _allContacts.RemoveAll(item => item.RawContactId == contact.RawContactId);

        if (SelectedContact is { } selected && selected.RawContactId == contact.RawContactId)
        {
            SelectedContact = null;
        }

        _accounts = BuildAccountList(_allContacts);
        ApplyFilters();
        UpdateCounts();
    }

    private bool CanDelete() => !IsBusy && ActiveModule switch
    {
        DataModule.Contacts => SelectedContact is not null && _session.Contacts is not null,
        DataModule.Calls => SelectedCall is not null && _session.CallLog is not null,
        DataModule.Messages => SelectedMessage is not null && _session.Messages is not null,
        _ => false
    };

    partial void OnSelectedCallChanged(CallLogEntry? value) => DeleteCommand.NotifyCanExecuteChanged();

    // ---------------------------------------------------------------- sidebar --

    [RelayCommand]
    private async Task SelectSidebarItemAsync(SidebarItem item)
    {
        foreach (var other in SidebarGroups.SelectMany(g => g.Items))
        {
            other.IsActive = ReferenceEquals(other, item);
        }

        ActiveSidebarItem = item;
        ActiveModule = item.Key.Split('.')[0] switch
        {
            "calls" => DataModule.Calls,
            "messages" => DataModule.Messages,
            "bookmarks" => DataModule.Bookmarks,
            "events" => DataModule.Events,
            "files" => DataModule.Files,
            _ => DataModule.Contacts
        };

        ActiveModuleTitle = item.Title;

        // Remember the section so that the next launch opens the same one.
        var settings = _services.Settings;
        if (!string.Equals(settings.Behaviour.LastModule, item.Key, StringComparison.Ordinal))
        {
            settings.Behaviour.LastModule = item.Key;
            _services.ApplySettings(settings);
        }

        if (IsBusy)
        {
            _refreshSelectedModule = _readOperation is not null;
            ApplyFilters();
            return;
        }

        if (_session.State != ConnectionState.Connected)
        {
            ApplyFilters();
            if (ActiveModule == DataModule.Files)
            {
                // Without a phone the directory cannot be read — show a hint in the browser.
                Files.StatusText = Loc.T("Нет соединения с телефоном.");
            }

            return;
        }

        // The section is already loaded — filter only, without re-reading from the phone.
        // A full re-read stays behind the "Refresh" and "Synchronize" buttons.
        var alreadyLoaded = ActiveModule switch
        {
            DataModule.Contacts => _allContacts.Count > 0,
            DataModule.Calls => _allCalls.Count > 0,
            DataModule.Messages => _allMessages.Count > 0,
            DataModule.Bookmarks => _allBookmarks.Count > 0,
            DataModule.Events => _allEvents.Count > 0,
            _ => false
        };

        if (alreadyLoaded)
        {
            ApplyFilters();
            return;
        }

        await RefreshAsync().ConfigureAwait(true);
    }

    /// <summary>Switches the language from the "View → Language" menu.</summary>
    [RelayCommand]
    private void ApplyLanguage(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return;
        }

        var settings = _services.Settings;
        settings.Appearance.Language = code;
        _services.ApplySettings(settings);
    }

    /// <summary>The interface language changed: texts built in code are rebuilt.</summary>
    private void OnLanguageChanged()
    {
        var activeKey = ActiveSidebarItem?.Key;

        // The skin/scheme option captions are text too; the lists are refreshed.
        RebuildAppearanceOptions();
        RebuildSidebar();

        if (activeKey is not null && FindSidebarItem(activeKey) is { } restored)
        {
            foreach (var other in SidebarGroups.SelectMany(g => g.Items))
            {
                other.IsActive = ReferenceEquals(other, restored);
            }

            ActiveSidebarItem = restored;
            ActiveModuleTitle = restored.Title;
        }

        UpdateConnectionUi();

        // Rebuild the counters in the recreated sidebar items.
        UpdateCounts();
        StatusText = Loc.T("Готово");
    }

    /// <summary>
    /// Rebuilds the skin and scheme lists so that their captions follow the interface language.
    /// The selection is restored by id and value; the settings are not touched.
    /// </summary>
    private void RebuildAppearanceOptions()
    {
        var skinId = SelectedSkin?.Id ?? _services.Settings.Appearance.SkinId;
        var flavour = SelectedFlavour?.Value ?? _services.Settings.Appearance.Flavour;

        _suppressAppearancePersist = true;
        try
        {
            SkinOptions.Clear();
            foreach (var skin in ADBPhoneExplorer.App.Skins.SkinCatalog.All)
            {
                SkinOptions.Add(new SkinOption(skin.Id, skin.LocalizedName));
            }

            FlavourOptions.Clear();
            FlavourOptions.Add(new FlavourOption(Loc.T("Как в системе"), ThemeFlavour.System));
            FlavourOptions.Add(new FlavourOption(Loc.T("Светлая"), ThemeFlavour.Light));
            FlavourOptions.Add(new FlavourOption(Loc.T("Тёмная"), ThemeFlavour.Dark));

            SelectedSkin = SkinOptions.FirstOrDefault(s => s.Id == skinId) ?? SkinOptions[0];
            SelectedFlavour = FlavourOptions.FirstOrDefault(f => f.Value == flavour) ?? FlavourOptions[0];
            OnPropertyChanged(nameof(SelectedSkin));
            OnPropertyChanged(nameof(SelectedFlavour));
        }
        finally
        {
            _suppressAppearancePersist = false;
        }
    }

    private void RebuildSidebar()
    {
        var expanded = SidebarGroups.ToDictionary(g => g.Title, g => g.IsExpanded);
        SidebarGroups.Clear();
        BuildSidebar();
        foreach (var group in SidebarGroups)
        {
            if (expanded.Count > 0)
            {
                group.IsExpanded = true;
            }
        }
    }

    private void BuildSidebar()
    {
        var contactsGroup = new SidebarGroup { Title = Loc.T("Контакты"), Icon = Geometry.Parse("M12 12a4 4 0 100-8 4 4 0 000 8zm0 2c-4 0-7 2-7 4v2h14v-2c0-2-3-4-7-4z") };
        contactsGroup.Items.Add(new SidebarItem { Key = "contacts.all", Title = Loc.T("Все контакты"), Icon = Geometry.Parse("M4 7h16M4 12h16M4 17h10") });
        contactsGroup.Items.Add(new SidebarItem { Key = "contacts.starred", Title = Loc.T("Избранные"), Icon = Geometry.Parse("M12 3l2.6 5.3 5.9.9-4.3 4.1 1 5.8-5.2-2.8-5.2 2.8 1-5.8L3.5 9.2l5.9-.9L12 3z") });

        var callsGroup = new SidebarGroup { Title = Loc.T("Журнал вызовов"), Icon = Geometry.Parse("M6 3h3l2 5-2 2a14 14 0 006 6l2-2 5 2v3a2 2 0 01-2 2A18 18 0 013 5a2 2 0 012-2z") };
        callsGroup.Items.Add(new SidebarItem { Key = "calls.all", Title = Loc.T("Все вызовы"), Icon = Geometry.Parse("M4 7h16M4 12h16M4 17h10") });
        callsGroup.Items.Add(new SidebarItem { Key = "calls.incoming", Title = Loc.T("Входящие вызовы"), Icon = Geometry.Parse("M4 5h16a2 2 0 012 2v10a2 2 0 01-2 2H4a2 2 0 01-2-2V7a2 2 0 012-2zm8 5v5m0 0l-2-2m2 2l2-2") });
        callsGroup.Items.Add(new SidebarItem { Key = "calls.outgoing", Title = Loc.T("Исходящие вызовы"), Icon = Geometry.Parse("M4 5h16a2 2 0 012 2v10a2 2 0 01-2 2H4a2 2 0 01-2-2V7a2 2 0 012-2zm8 10V10m0 0l-2 2m2-2l2 2") });
        callsGroup.Items.Add(new SidebarItem { Key = "calls.missed", Title = Loc.T("Пропущенные"), Icon = Geometry.Parse("M3 12h4l2 5 3-9 2 4h5") });

        var messagesGroup = new SidebarGroup { Title = Loc.T("Сообщения"), Icon = Geometry.Parse("M4 5h16v11H8l-4 4V5z") };
        messagesGroup.Items.Add(new SidebarItem { Key = "messages.all", Title = Loc.T("Все сообщения"), Icon = Geometry.Parse("M4 7h16M4 12h16M4 17h10") });
        messagesGroup.Items.Add(new SidebarItem { Key = "messages.inbox", Title = Loc.T("Входящие"), Icon = Geometry.Parse("M12 4v9m0 0l-4-4m4 4l4-4M4 17h16") });
        messagesGroup.Items.Add(new SidebarItem { Key = "messages.sent", Title = Loc.T("Исходящие"), Icon = Geometry.Parse("M4 12l16-7-7 16-2-7-7-2z") });

        var organizerGroup = new SidebarGroup { Title = Loc.T("Органайзер"), Icon = Geometry.Parse("M5 4h14a2 2 0 012 2v13a2 2 0 01-2 2H5a2 2 0 01-2-2V6a2 2 0 012-2zm0 5h14M8 2v4m8-4v4") };
        organizerGroup.Items.Add(new SidebarItem { Key = "events.all", Title = Loc.T("События календаря"), Icon = Geometry.Parse("M5 4h14a2 2 0 012 2v13a2 2 0 01-2 2H5a2 2 0 01-2-2V6a2 2 0 012-2zm0 5h14M8 2v4m8-4v4") });

        var bookmarksGroup = new SidebarGroup { Title = Loc.T("Закладки"), Icon = Geometry.Parse("M6 3h12v18l-6-4-6 4V3z") };
        bookmarksGroup.Items.Add(new SidebarItem { Key = "bookmarks.all", Title = Loc.T("Все закладки"), Icon = Geometry.Parse("M6 3h12v18l-6-4-6 4V3z") });

        var filesGroup = new SidebarGroup { Title = Loc.T("Файлы"), Icon = Geometry.Parse("M3 7h6l2 2h10v10H3V7z") };
        filesGroup.Items.Add(new SidebarItem { Key = "files.all", Title = Loc.T("Обозреватель файлов"), Icon = Geometry.Parse("M3 7h6l2 2h10v10H3V7z") });

        foreach (var item in new[] { contactsGroup, callsGroup, messagesGroup, organizerGroup, bookmarksGroup, filesGroup }
                     .SelectMany(g => g.Items))
        {
            item.SelectCommand = SelectSidebarItemCommand;
        }

        SidebarGroups.Add(contactsGroup);
        SidebarGroups.Add(callsGroup);
        SidebarGroups.Add(messagesGroup);
        SidebarGroups.Add(organizerGroup);
        SidebarGroups.Add(bookmarksGroup);
        SidebarGroups.Add(filesGroup);
    }

    // ---------------------------------------------------------------- calendar --

    partial void OnIsCalendarMonthViewChanged(bool value)
    {
        OnPropertyChanged(nameof(IsCalendarMonthVisible));
        OnPropertyChanged(nameof(IsCalendarListVisible));

        if (value && IsEventsModule)
        {
            RebuildCalendar();
        }
    }

    /// <summary>Rebuilds the month grid from the already loaded events.</summary>
    public void RebuildCalendar()
    {
        CalendarMonthTitle = _calendarMonth.ToString("MMMM yyyy",
            System.Globalization.CultureInfo.CurrentCulture);

        var byDay = _allEvents
            .Where(item => item.Start is not null)
            .GroupBy(item => item.Start!.Value.Date)
            .ToDictionary(group => group.Key, group => group
                .OrderByDescending(item => item.AllDay)
                .ThenBy(item => item.StartMillis)
                .ToList());

        var firstOfMonth = new DateTime(_calendarMonth.Year, _calendarMonth.Month, 1);
        var offset = ((int)firstOfMonth.DayOfWeek + 6) % 7; // Monday = 0
        var start = firstOfMonth.AddDays(-offset);
        var today = DateTime.Today;

        CalendarWeeks.Clear();
        var week = 0;
        var cursor = start;

        // Six weeks — that is how many rows the MPE month view has.
        for (var row = 0; row < 6; row++)
        {
            var days = new List<CalendarDayCell>(7);
            for (var column = 0; column < 7; column++)
            {
                var cell = new CalendarDayCell(
                    cursor,
                    cursor.Month == _calendarMonth.Month && cursor.Year == _calendarMonth.Year,
                    cursor == today);

                if (byDay.TryGetValue(cursor, out var dayEvents))
                {
                    foreach (var item in dayEvents.Take(3))
                    {
                        cell.Events.Add(new CalendarDayEvent(item));
                    }

                    cell.HiddenCount = Math.Max(0, dayEvents.Count - 3);
                }

                days.Add(cell);
                cursor = cursor.AddDays(1);
            }

            week++;
            var weekNumber = System.Globalization.ISOWeek.GetWeekOfYear(days[0].Date);
            CalendarWeeks.Add(new CalendarWeekRow(weekNumber, days));
        }
    }

    [RelayCommand]
    private void PreviousMonth()
    {
        _calendarMonth = _calendarMonth.AddMonths(-1);
        RebuildCalendar();
    }

    [RelayCommand]
    private void NextMonth()
    {
        _calendarMonth = _calendarMonth.AddMonths(1);
        RebuildCalendar();
    }

    [RelayCommand]
    private void CalendarToday()
    {
        _calendarMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        RebuildCalendar();
    }

    [RelayCommand]
    private void ToggleCalendarView() => IsCalendarMonthView = !IsCalendarMonthView;

    /// <summary>New event (button in the calendar or the menu).</summary>
    [RelayCommand]
    private async Task AddEventAsync()
    {
        await AddEventOnAsync(DateTime.Today).ConfigureAwait(true);
    }

    /// <summary>New event on a specific day (double click on a month cell).</summary>
    [RelayCommand]
    private async Task AddEventOnAsync(DateTime? date)
    {
        if (_session.State != ConnectionState.Connected)
        {
            await _services.Dialogs.ShowMessageAsync(Loc.T("Календарь"),
                Loc.T("Подключите телефон, чтобы добавлять события.")).ConfigureAwait(true);
            return;
        }

        var calendar = _session.Organizer;
        if (calendar is null)
        {
            await _services.Dialogs.ShowErrorAsync(Loc.T("Календарь"),
                Loc.T("Календарь недоступен на этом телефоне.")).ConfigureAwait(true);
            return;
        }

        var created = await _windows.ShowAddEventAsync(date ?? DateTime.Today).ConfigureAwait(true);
        if (!created)
        {
            return;
        }

        StatusText = Loc.T("Событие добавлено");
        await RefreshAsync().ConfigureAwait(true);
    }

    // ------------------------------------------------------------------ menus --

    [RelayCommand]
    private async Task OpenSettingsAsync()
    {
        DiagnosticsLog.Mark("настройки: открываю окно");
        await _windows.ShowSettingsAsync().ConfigureAwait(true);
        DiagnosticsLog.Mark("настройки: диалог закрылся, обновляю главное окно");
        var settings = _services.Settings;
        IsSidebarVisible = settings.Appearance.ShowSidebar;
        IsStatusBarVisible = settings.Appearance.ShowStatusBar;
        UiFontSize = settings.Appearance.FontSize > 0 ? settings.Appearance.FontSize : 13;
        RowHeight = settings.Appearance.RowHeight > 0 ? settings.Appearance.RowHeight : 26;
        ShowVerboseCommand = settings.Connection.VerboseCommandLog;
        SelectedSkin = SkinOptions.FirstOrDefault(s => s.Id == settings.Appearance.SkinId) ?? SkinOptions[0];
        SelectedFlavour = FlavourOptions.FirstOrDefault(f => f.Value == settings.Appearance.Flavour) ?? FlavourOptions[0];
        DiagnosticsLog.Mark("настройки: главное окно обновлено");
    }

    [RelayCommand]
    private Task OpenDeviceInfoAsync() => _windows.ShowDeviceInfoAsync();

    [RelayCommand]
    private Task OpenDiagnosticsAsync() => _windows.ShowDiagnosticsAsync();

    [RelayCommand]
    private Task OpenCommandLogAsync() => _windows.ShowCommandLogAsync();

    [RelayCommand]
    private Task OpenMultiSyncAsync() => _windows.ShowMultiSyncAsync();

    [RelayCommand]
    private Task OpenAboutAsync() => _windows.ShowAboutAsync();

    /// <summary>Phone file browser (as in MyPhoneExplorer).</summary>
    [RelayCommand]
    private Task OpenFileBrowserAsync() => _windows.ShowFileBrowserAsync();

    [RelayCommand]
    private void ToggleSidebar()
    {
        IsSidebarVisible = !IsSidebarVisible;
        var settings = _services.Settings;
        settings.Appearance.ShowSidebar = IsSidebarVisible;
        _services.ApplySettings(settings);
    }

    [RelayCommand]
    private void ToggleStatusBar()
    {
        IsStatusBarVisible = !IsStatusBarVisible;
        var settings = _services.Settings;
        settings.Appearance.ShowStatusBar = IsStatusBarVisible;
        _services.ApplySettings(settings);
    }

    [RelayCommand]
    private void ApplySkin(string? skinId)
    {
        if (string.IsNullOrWhiteSpace(skinId))
        {
            return;
        }

        SelectedSkin = SkinOptions.FirstOrDefault(s => s.Id == skinId) ?? SkinOptions[0];
    }

    /// <summary>Exports contacts to vCard.</summary>
    [RelayCommand]
    private async Task BackupVCardAsync()
    {
        if (_allContacts.Count == 0)
        {
            await _services.Dialogs.ShowMessageAsync(Loc.T("Экспорт"), Loc.T("Список контактов пуст — сначала загрузите данные.")).ConfigureAwait(true);
            return;
        }

        var suggested = $"ADBPE-contacts-{DateTime.Now:yyyy-MM-dd}.vcf";
        var path = await _services.Dialogs
            .PickSaveFileAsync(Loc.T("Сохранить резервную копию (vCard)"), suggested, "vCard", "vcf")
            .ConfigureAwait(true);

        if (path is null)
        {
            return;
        }

        try
        {
            await File.WriteAllTextAsync(path, VCardWriter.Write(_allContacts)).ConfigureAwait(true);
            RememberBackupFolder(path);
            StatusText = Loc.T("Экспортировано контактов: {0} → {1}", _allContacts.Count, Path.GetFileName(path));
            await _services.Dialogs.ShowMessageAsync(Loc.T("Экспорт завершён"),
                Loc.T("Сохранено {0} контактов в файл: {1}", _allContacts.Count, path)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await _services.Dialogs.ShowErrorAsync(Loc.T("Ошибка экспорта"), ex.Message).ConfigureAwait(true);
        }
    }

    /// <summary>Exports contacts to CSV (for Excel).</summary>
    [RelayCommand]
    private async Task BackupCsvAsync()
    {
        if (_allContacts.Count == 0)
        {
            await _services.Dialogs.ShowMessageAsync(Loc.T("Экспорт"), Loc.T("Список контактов пуст — сначала загрузите данные.")).ConfigureAwait(true);
            return;
        }

        var suggested = $"ADBPE-contacts-{DateTime.Now:yyyy-MM-dd}.csv";
        var path = await _services.Dialogs
            .PickSaveFileAsync(Loc.T("Сохранить резервную копию (CSV)"), suggested, "CSV", "csv")
            .ConfigureAwait(true);

        if (path is null)
        {
            return;
        }

        try
        {
            await File.WriteAllTextAsync(path, CsvContacts.Write(_allContacts), System.Text.Encoding.UTF8).ConfigureAwait(true);
            RememberBackupFolder(path);
            StatusText = Loc.T("Экспортировано в CSV: {0}", _allContacts.Count);
            await _services.Dialogs.ShowMessageAsync(Loc.T("Экспорт завершён"),
                Loc.T("Сохранено {0} контактов в файл: {1}", _allContacts.Count, path)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await _services.Dialogs.ShowErrorAsync(Loc.T("Ошибка экспорта"), ex.Message).ConfigureAwait(true);
        }
    }

    /// <summary>Imports contacts from vCard/CSV to the phone.</summary>
    [RelayCommand(CanExecute = nameof(CanUseDevice))]
    private async Task RestoreBackupAsync()
    {
        if (_session.Contacts is null)
        {
            return;
        }

        var path = await _services.Dialogs
            .PickOpenFileAsync(Loc.T("Выберите файл резервной копии"), Loc.T("Контакты (vCard, CSV)"), new[] { "vcf", "vcard", "csv" })
            .ConfigureAwait(true);

        if (path is null)
        {
            return;
        }

        await ImportContactsFromFileAsync(path, askConfirmation: true).ConfigureAwait(true);
    }

    /// <summary>Reads a contacts file and creates those contacts on the phone.</summary>
    private async Task ImportContactsFromFileAsync(string path, bool askConfirmation)
    {
        if (_session.Contacts is null)
        {
            await _services.Dialogs.ShowErrorAsync(Loc.T("Импорт"), Loc.T("Нет соединения с телефоном.")).ConfigureAwait(true);
            return;
        }

        List<Contact> parsed;
        try
        {
            var text = await File.ReadAllTextAsync(path).ConfigureAwait(true);
            parsed = path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
                ? CsvContacts.Read(text)
                : VCardReader.Read(text);
        }
        catch (Exception ex)
        {
            await _services.Dialogs.ShowErrorAsync(Loc.T("Ошибка чтения файла"), ex.Message).ConfigureAwait(true);
            return;
        }

        if (parsed.Count == 0)
        {
            await _services.Dialogs.ShowMessageAsync(Loc.T("Импорт"), Loc.T("В файле не найдено ни одного контакта.")).ConfigureAwait(true);
            return;
        }

        if (askConfirmation)
        {
            var confirmed = await _services.Dialogs.ConfirmAsync(Loc.T("Импорт контактов"),
                Loc.T("Импортировать {0} контактов из файла «{1}» на телефон?", parsed.Count, Path.GetFileName(path)),
                Loc.T("Импортировать"), Loc.T("Отмена")).ConfigureAwait(true);

            if (!confirmed)
            {
                return;
            }
        }

        IsBusy = true;
        IsProgressVisible = true;
        var total = parsed.Count;
        var done = 0;

        try
        {
            // "content insert" cannot carry a value with a colon — the shell tool splits the
            // binding on every colon ("Binding not well formed"). The phone's own contacts app
            // imports a vCard file correctly, so such contacts (usually an address or a note) go
            // through it; the user confirms the import on the phone.
            var tricky = parsed.Where(ContactsVCardImporter.NeedsVCardImport).ToList();
            var simple = parsed.Where(contact => !ContactsVCardImporter.NeedsVCardImport(contact)).ToList();

            // A big import goes through the phone's contacts app: one vCard file instead of
            // thousands of shell commands (and it is the only way for values with a colon).
            var useVCardBatch = parsed.Count > VCardBatchThreshold;

            if (useVCardBatch)
            {
                StatusText = Loc.T("Импорт через приложение контактов: {0}", total);
                var importer = new ContactsVCardImporter(_session.Transport
                    ?? throw new InvalidOperationException(Loc.T("Нет соединения с телефоном.")));
                await importer.ImportAsync(parsed).ConfigureAwait(true);
                done = total;
                ProgressValue = 100;

                StatusText = Loc.T("На телефоне откройте экран импорта и нажмите «Импорт»…");
                var added = await importer
                    .WaitForImportAsync(total, TimeSpan.FromSeconds(120))
                    .ConfigureAwait(true);

                await ReportImportResultAsync(added, total, importer.LastComponent).ConfigureAwait(true);
            }
            else
            {
                var account = await ResolveAccountAsync().ConfigureAwait(true);
                foreach (var contact in simple)
                {
                    await _session.Contacts.CreateContactAsync(contact, account).ConfigureAwait(true);
                    done++;
                    ProgressValue = 100.0 * done / total;
                    StatusText = Loc.T("Импорт контактов: {0} из {1}", done, total);
                }

                if (tricky.Count > 0)
                {
                    StatusText = Loc.T("Импорт через приложение контактов: {0} из {1}", done, total);
                    var importer = new ContactsVCardImporter(_session.Transport
                        ?? throw new InvalidOperationException(Loc.T("Нет соединения с телефоном.")));
                    await importer.ImportAsync(tricky).ConfigureAwait(true);
                    done += tricky.Count;
                    ProgressValue = 100;

                    StatusText = Loc.T("На телефоне откройте экран импорта и нажмите «Импорт»…");
                    var addedByFile = await importer
                        .WaitForImportAsync(tricky.Count, TimeSpan.FromSeconds(120))
                        .ConfigureAwait(true);

                    await ReportImportResultAsync(addedByFile + done - tricky.Count, total, importer.LastComponent)
                        .ConfigureAwait(true);
                }
            }

            RememberBackupFolder(path);
        }
        catch (Exception ex)
        {
            // The "content" tool answers a rejected write with its own usage text (several kilobytes
            // of help). That text must not fill the dialog: the log keeps it, the dialog explains it.
            var details = ex.Message.Contains("usage: adb shell content", StringComparison.OrdinalIgnoreCase)
                ? Loc.T("Телефон отклонил запись в контакты. Полный ответ утилиты content записан в журнал ошибок (Дополнительно → Открыть журнал ошибок).")
                : ex.Message;

            await _services.Dialogs.ShowErrorAsync(Loc.T("Ошибка импорта"),
                Loc.T("Импортировано {0} из {1}.", done, total) + Environment.NewLine + details).ConfigureAwait(true);
            return;
        }
        finally
        {
            IsBusy = false;
            IsProgressVisible = false;
            ProgressValue = 0;
        }

        await RefreshAsync().ConfigureAwait(true);

        // The file route already reported the real result (it waits for the confirmation on the
        // phone), so only the direct-insert route says "added N contacts" here.
        if (done == total && parsed.Count <= VCardBatchThreshold)
        {
            await _services.Dialogs.ShowMessageAsync(Loc.T("Импорт завершён"),
                Loc.T("Добавлено контактов: {0}.", done)).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Tells the user what really happened: the contacts application needs a confirmation on the
    /// phone, so "the file has been opened" is not the same as "the contacts were imported".
    /// </summary>
    private async Task ReportImportResultAsync(int added, int expected, string? component)
    {
        if (added >= expected)
        {
            StatusText = Loc.T("Импортировано контактов: {0}", added);
            await _services.Dialogs.ShowMessageAsync(Loc.T("Импорт завершён"),
                Loc.T("Импортировано контактов: {0}.", added)).ConfigureAwait(true);
            return;
        }

        if (added > 0)
        {
            StatusText = Loc.T("Импортировано контактов: {0} из {1}", added, expected);
            await _services.Dialogs.ShowMessageAsync(Loc.T("Импорт завершён"),
                Loc.T("Импортировано контактов: {0} из {1}. Остальные не подтверждены на телефоне.", added, expected))
                .ConfigureAwait(true);
            return;
        }

        StatusText = Loc.T("Импорт не подтверждён на телефоне");
        await _services.Dialogs.ShowErrorAsync(Loc.T("Импорт не выполнен"),
            Loc.T("На телефоне открылся экран импорта контактов, но подтверждение не нажато, поэтому контакты не добавились. Повторите импорт и нажмите на телефоне кнопку «Импорт». Приложение: {0}",
                component ?? "Contacts")).ConfigureAwait(true);
    }

    private void RememberBackupFolder(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        var settings = _services.Settings;
        settings.Behaviour.LastBackupDirectory = directory;
        _services.ApplySettings(settings);
    }

    /// <summary>Copies the last error text to the clipboard — it can be forwarded without a screenshot.</summary>
    [RelayCommand]
    private async Task CopyLastErrorAsync()
    {
        var text = ErrorLog.LastError;

        if (string.IsNullOrWhiteSpace(text))
        {
            await _services.Dialogs.ShowMessageAsync(Loc.T("Ошибок не было"),
                Loc.T("За эту сессию ошибок не зафиксировано.")).ConfigureAwait(true);
            return;
        }

        CopyToClipboardRequested?.Invoke(this, text);
        await _services.Dialogs.ShowMessageAsync(Loc.T("Ошибка скопирована"),
            Loc.T("Текст последней ошибки скопирован в буфер обмена — его можно вставить в чат или письмо."))
            .ConfigureAwait(true);
    }

    /// <summary>Shows the full error log (errors.log file).</summary>
    [RelayCommand]
    private async Task ShowErrorLogAsync()
    {
        var text = ErrorLog.ReadAll();

        if (string.IsNullOrWhiteSpace(text))
        {
            await _services.Dialogs.ShowMessageAsync(Loc.T("Журнал ошибок"),
                Loc.T("Журнал пуст: {0}", ErrorLog.FilePath)).ConfigureAwait(true);
            return;
        }

        // The last 8000 characters are enough to understand the cause.
        var trimmed = text.Length > 8000 ? text[^8000..] : text;
        await _services.Dialogs.ShowMessageAsync(Loc.T("Журнал ошибок: {0}", ErrorLog.FilePath), trimmed)
            .ConfigureAwait(true);
    }

    /// <summary>Reveals the settings directory in the file manager (useful for diagnostics).</summary>
    [RelayCommand]
    private async Task OpenSettingsFolderAsync()
    {
        var directory = Path.GetDirectoryName(_services.SettingsStore.FilePath);
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        await _services.Dialogs.ShowMessageAsync(Loc.T("Каталог настроек"), directory).ConfigureAwait(true);
    }

    [RelayCommand]
    private void Exit() => Environment.Exit(0);

    /// <summary>Access to settings for the settings window.</summary>
    public AppServices Services => _services;

    /// <summary>Data needed by the multi-sync window.</summary>
    public IReadOnlyList<Contact> AllContacts => _allContacts;

    public IReadOnlyList<ContactGroup> Groups => _groups;

    public IReadOnlyList<ContactAccount> Accounts => _accounts;

    internal DeviceSession Session => _session;
}
