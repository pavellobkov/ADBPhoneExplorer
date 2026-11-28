using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Adb;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Settings;
using ADBPhoneExplorer.Core.Simulation;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>State of the phone session.</summary>
public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Failed
}

/// <summary>
/// One session with the phone: owns the transport and all services that talk
/// to the Android content providers through <c>adb shell</c>.
/// </summary>
public sealed class DeviceSession : IAsyncDisposable
{
    private readonly List<string> _commandLog = new();
    private readonly object _logLock = new();

    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;

    public IDeviceTransport? Transport { get; private set; }

    public ContactsService? Contacts { get; private set; }

    public CallLogService? CallLog { get; private set; }

    public MessagesService? Messages { get; private set; }

    public BookmarksService? Bookmarks { get; private set; }

    public OrganizerService? Organizer { get; private set; }

    public DeviceInfoService? DeviceInfo { get; private set; }

    /// <summary>Contact photos: read via content read + pull, written through vCard import.</summary>
    public ContactsPhotoService? Photos { get; private set; }

    /// <summary>SMS backup.</summary>
    public SmsBackupService? SmsBackup { get; private set; }

    /// <summary>Calendar backup.</summary>
    public CalendarBackupService? CalendarBackup { get; private set; }

    /// <summary>Immediate SMS sending through phone UI automation.</summary>
    public SmsSendService? SmsSender { get; private set; }

    /// <summary>Phone file browser.</summary>
    public FileBrowserService? Files { get; private set; }

    /// <summary>Incoming calls and messages monitor.</summary>
    public PhoneEventMonitor? Events { get; private set; }

    /// <summary>Answering and ending calls from the computer.</summary>
    public CallControlService? Calls { get; private set; }

    public DeviceInfo? LastDeviceInfo { get; private set; }

    /// <summary>Last connection error.</summary>
    public string? LastError { get; private set; }

    /// <summary>Executed shell command log.</summary>
    public IReadOnlyList<string> CommandLog
    {
        get
        {
            lock (_logLock)
            {
                return _commandLog.ToList();
            }
        }
    }

    public event EventHandler? StateChanged;

    public event EventHandler<string>? CommandLogged;

    public event EventHandler<string>? ConnectionLost;

    /// <summary>Connects to the phone using the current settings.</summary>
    public async Task<bool> ConnectAsync(
        ConnectionSettings settings,
        IProgress<ProgressReport>? progress = null,
        CancellationToken cancellationToken = default)
    {
        await DisconnectAsync().ConfigureAwait(false);

        State = ConnectionState.Connecting;
        LastError = null;
        StateChanged?.Invoke(this, EventArgs.Empty);
        progress?.Report(new ProgressReport(Loc.T("Подключение к устройству…"), 10));

        IDeviceTransport transport = settings.Mode == ConnectionMode.Demo
            ? new SimulatedShellTransport(new SimulatedPhone(Localizer.Instance.Language), simulateLatency: false)
            : new AdbShellTransport(settings);

        transport.ConnectionLost += OnTransportConnectionLost;

        try
        {
            await transport.ConnectAsync(cancellationToken).ConfigureAwait(false);
            progress?.Report(new ProgressReport(Loc.T("Чтение сведений об устройстве…"), 60));
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            State = ConnectionState.Failed;
            StateChanged?.Invoke(this, EventArgs.Empty);
            await transport.DisposeAsync().ConfigureAwait(false);
            return false;
        }

        Attach(transport);

        try
        {
            LastDeviceInfo = await DeviceInfo!.GetDeviceInfoAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LastDeviceInfo = null;
        }

        State = ConnectionState.Connected;
        StateChanged?.Invoke(this, EventArgs.Empty);
        progress?.Report(new ProgressReport(Loc.T("Готово"), 100));
        return true;
    }

    /// <summary>Attaches an already prepared transport (e.g. the demo transport from tests).</summary>
    public void Attach(IDeviceTransport transport)
    {
        ArgumentNullException.ThrowIfNull(transport);

        Transport = transport;
        Contacts = Track(new ContactsService(transport));
        CallLog = Track(new CallLogService(transport));
        Messages = Track(new MessagesService(transport));
        Bookmarks = Track(new BookmarksService(transport));
        Organizer = Track(new OrganizerService(transport));
        DeviceInfo = Track(new DeviceInfoService(transport));
        Photos = Track(new ContactsPhotoService(transport));
        SmsBackup = Track(new SmsBackupService(transport));
        CalendarBackup = Track(new CalendarBackupService(transport));
        SmsSender = Track(new SmsSendService(transport));
        Events = Track(new PhoneEventMonitor(transport));
        Calls = Track(new CallControlService(transport));
        Files = new FileBrowserService(transport);
        State = ConnectionState.Connected;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task DisconnectAsync()
    {
        if (Transport is not null)
        {
            Transport.ConnectionLost -= OnTransportConnectionLost;
            try
            {
                await Transport.DisconnectAsync().ConfigureAwait(false);
                await Transport.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A dropped connection must not crash the application.
            }
        }

        Transport = null;
        Contacts = null;
        CallLog = null;
        Messages = null;
        Bookmarks = null;
        Organizer = null;
        DeviceInfo = null;
        Photos = null;
        SmsBackup = null;
        CalendarBackup = null;
        SmsSender = null;
        Events = null;
        Calls = null;
        Files = null;
        LastDeviceInfo = null;
        if (State != ConnectionState.Failed)
        {
            State = ConnectionState.Disconnected;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());

    private T Track<T>(T repository)
        where T : ContentRepository
    {
        repository.CommandExecuted += (_, command) => LogCommand(command);
        return repository;
    }

    private void LogCommand(string command)
    {
        lock (_logLock)
        {
            _commandLog.Add(command);
            if (_commandLog.Count > 500)
            {
                _commandLog.RemoveRange(0, 100);
            }
        }

        CommandLogged?.Invoke(this, command);
    }

    private void OnTransportConnectionLost(object? sender, string message)
    {
        State = ConnectionState.Failed;
        LastError = message;
        StateChanged?.Invoke(this, EventArgs.Empty);
        ConnectionLost?.Invoke(this, message);
    }
}
