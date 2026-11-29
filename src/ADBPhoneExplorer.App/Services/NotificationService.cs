using Avalonia.Controls;
using Avalonia.Threading;
using ADBPhoneExplorer.App.Views;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Services;

namespace ADBPhoneExplorer.App.Services;

/// <summary>
/// Watches incoming calls and messages and shows notifications:
/// a pop-up window in the bottom-right corner and a red tray icon.
/// </summary>
public sealed class NotificationService : IDisposable
{
    private readonly AppServices _services;
    private DispatcherTimer? _timer;
    private DispatcherTimer? _alertResetTimer;
    private bool _isPolling;
    private TrayIconService? _trayIcon;
    private CallStateSnapshot? _lastCallState;
    private NotificationWindow? _callWindow;
    private string? _shownRingingNumber;
    private bool _alertFromCall;

    // An outgoing call placed from the application: the window with the "Reset" button is open
    // and the call is monitored until it ends.
    private CancellationTokenSource? _callWatch;
    private NotificationWindow? _outgoingWindow;
    private bool _outgoingWatching;
    private bool _outgoingSeenOffHook;
    private long _outgoingStartedAt;

    /// <summary>The alert must stay on while a call is in progress (the reset timer is ignored).</summary>
    private bool _alertHold;

    public NotificationService(AppServices services)
    {
        _services = services;
    }

    /// <summary>The last notification (for the log and tests).</summary>
    public string? LastNotification { get; private set; }

    /// <summary>
    /// An outgoing call was placed from the application: the tray icon turns red and a window with
    /// the "Reset" button appears. The window closes by itself when the conversation ends.
    /// </summary>
    public void BeginOutgoingCall(string? number, string? name)
    {
        EndOutgoingCall(clearAlert: false);

        _outgoingSeenOffHook = false;
        _outgoingStartedAt = Environment.TickCount64;

        _outgoingWindow = NotificationWindow.ForOutgoingCall(number, name, onReset: () => _ = HangUpAsync());
        _outgoingWindow.Closed += (_, _) => _outgoingWindow = null;
        Show(_outgoingWindow);

        var who = string.IsNullOrWhiteSpace(name) ? number ?? "?" : name;
        LastNotification = Loc.T("Исходящий звонок: {0}", who);
        _alertFromCall = true;
        _alertHold = true;
        SetAlert(true, LastNotification);
        NotificationShown?.Invoke(this, LastNotification);

        _outgoingWatching = true;
        _callWatch = new CancellationTokenSource();
        _ = WatchOutgoingCallAsync(_callWatch.Token);
    }

    /// <summary>Reads the call state every two seconds until the conversation is over.</summary>
    private async Task WatchOutgoingCallAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(true);
                await CheckOutgoingCallAsync().ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            // The call is over or the application is closing — nothing to do.
        }
        catch (Exception)
        {
            // Watching runs in the background: errors must not disturb the application.
        }
    }

    /// <summary>Reads the call state and closes the outgoing call window when the call is over.</summary>
    private async Task CheckOutgoingCallAsync()
    {
        if (!_outgoingWatching)
        {
            return;
        }

        var calls = _services.Session.Calls;
        if (calls is null || _services.Session.State != ConnectionState.Connected)
        {
            LastNotification = Loc.T("Звонок прерван: телефон отключён");
            EndOutgoingCall(clearAlert: true);
            return;
        }

        var snapshot = await calls.ReadStateAsync().ConfigureAwait(true);
        var elapsed = TimeSpan.FromMilliseconds(Environment.TickCount64 - _outgoingStartedAt);

        switch (snapshot.State)
        {
            case CallState.OffHook:
            case CallState.Ringing:
                _outgoingSeenOffHook = true;
                return;
            case CallState.Unknown:
                // The state cannot be read on this firmware: close the window by timeout only.
                if (elapsed > TimeSpan.FromSeconds(90))
                {
                    EndOutgoingCall(clearAlert: true);
                }

                return;
        }

        // CallState.Idle
        if (_outgoingSeenOffHook)
        {
            LastNotification = Loc.T("Звонок завершён");
            EndOutgoingCall(clearAlert: true);
            NotificationShown?.Invoke(this, LastNotification);
            return;
        }

        // The phone has not put the call through yet: give it a few seconds to connect.
        if (elapsed > TimeSpan.FromSeconds(20))
        {
            LastNotification = Loc.T("Звонок не начался");
            EndOutgoingCall(clearAlert: true);
            NotificationShown?.Invoke(this, LastNotification);
        }
    }

    /// <summary>Closes the outgoing call window and stops watching the call.</summary>
    private void EndOutgoingCall(bool clearAlert)
    {
        _outgoingWatching = false;
        _callWatch?.Cancel();
        _callWatch = null;

        var window = _outgoingWindow;
        _outgoingWindow = null;
        if (window is not null)
        {
            try
            {
                window.CloseQuietly();
            }
            catch (Exception)
            {
                // The window may already be closed.
            }
        }

        if (!clearAlert)
        {
            return;
        }

        _alertHold = false;
        if (_alertFromCall)
        {
            _alertFromCall = false;
            SetAlert(false);
        }
    }

    /// <summary>The window of the outgoing call in progress (null when there is no call).</summary>
    public NotificationWindow? OutgoingCallWindow => _outgoingWindow;

    /// <summary>A notification is shown (a red icon glows in the tray).</summary>
    public bool IsAlertActive { get; private set; }

    public event EventHandler<string>? NotificationShown;

    /// <summary>Connects the tray icon (so that it can be highlighted in red).</summary>
    public void AttachTrayIcon(TrayIconService trayIcon) => _trayIcon = trayIcon;

    /// <summary>Starts polling for incoming events.</summary>
    public void Start()
    {
        if (!_services.Settings.Behaviour.ShowNotifications)
        {
            return;
        }

        _timer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Start();

        _alertResetTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _alertResetTimer.Tick -= OnAlertReset;
        _alertResetTimer.Tick += OnAlertReset;
    }

    /// <summary>Stops polling (for example, when the phone is disconnected).</summary>
    public void Stop() => _timer?.Stop();

    private void OnAlertReset(object? sender, EventArgs e)
    {
        _alertResetTimer?.Stop();

        // A call is in progress: the icon stays red until the conversation ends.
        if (_alertHold)
        {
            return;
        }

        SetAlert(false);
    }

    private void SetAlert(bool active, string? message = null)
    {
        IsAlertActive = active;
        _trayIcon?.SetAlert(active, message);

        if (active && !_alertHold)
        {
            _alertResetTimer?.Stop();
            _alertResetTimer?.Start();
        }
    }

    private async void OnTick(object? sender, EventArgs e)
    {
        if (_isPolling)
        {
            return;
        }

        var monitor = _services.Session.Events;
        if (monitor is null || _services.Session.State != ConnectionState.Connected)
        {
            return;
        }

        _isPolling = true;
        try
        {
            // 1. Real call state: while the phone is ringing, show the window with buttons.
            await PollCallStateAsync().ConfigureAwait(true);

            var (calls, messages) = await monitor.PollAsync().ConfigureAwait(true);

            // The log has an entry about an incoming call — it has already ended
            // (the caller hung up or the conversation ended), so no control buttons.
            foreach (var call in calls)
            {
                var who = string.IsNullOrWhiteSpace(call.Name) ? call.Number ?? "?" : call.Name;
                Show(NotificationWindow.ForCall(call.Number, call.Name, showActions: false));

                LastNotification = Loc.T("Пропущенный звонок: {0}", who);
                SetAlert(true, LastNotification);
                NotificationShown?.Invoke(this, LastNotification);
            }

            // New message: a pop-up window + the text in the tray icon tooltip.
            foreach (var message in messages)
            {
                Show(NotificationWindow.ForSms(message.Address, message.Body));
                LastNotification = Loc.T("Новое сообщение от {0}", message.Address ?? "?");
                SetAlert(true, $"{LastNotification}: {Shorten(message.Body)}");
                NotificationShown?.Invoke(this, LastNotification);
            }
        }
        catch (Exception)
        {
            // Polling runs in the background: errors must not disturb the application.
        }
        finally
        {
            _isPolling = false;
        }
    }

    /// <summary>
    /// Polls the call state. While the phone is ringing, the "Answer / Hang up" window is open;
    /// when the call ends, the window closes by itself.
    /// </summary>
    private async Task PollCallStateAsync()
    {
        var calls = _services.Session.Calls;
        if (calls is null)
        {
            return;
        }

        var snapshot = await calls.ReadStateAsync().ConfigureAwait(true);
        var previous = _lastCallState;
        _lastCallState = snapshot;

        if (snapshot.State == CallState.Unknown)
        {
            return;
        }

        if (snapshot.IsRinging)
        {
            // Do not show the same call twice (the user may have closed the window).
            if (string.Equals(_shownRingingNumber, snapshot.Number, StringComparison.Ordinal)
                && _shownRingingNumber is not null)
            {
                return;
            }

            CloseCallWindow();
            _shownRingingNumber = snapshot.Number;

            var number = snapshot.Number;
            _callWindow = NotificationWindow.ForCall(
                number,
                null,
                onAnswer: () => _ = AnswerCallAsync(),
                onHangUp: () => _ = HangUpAsync());
            _callWindow.Closed += (_, _) => _callWindow = null;

            LastNotification = Loc.T("Входящий звонок: {0}", number ?? "?");
            _alertFromCall = true;
            SetAlert(true, LastNotification);
            Show(_callWindow);
            NotificationShown?.Invoke(this, LastNotification);
            return;
        }

        // The call ended (or was answered on the phone) — remove the call window
        // and immediately restore the icon to its normal color (red stayed until the reset timer expired).
        if (previous is { IsRinging: true })
        {
            CloseCallWindow();

            if (_alertFromCall)
            {
                _alertFromCall = false;
                SetAlert(false);
            }
        }

        _shownRingingNumber = null;
    }

    private void CloseCallWindow()
    {
        try
        {
            _callWindow?.Close();
        }
        catch (Exception)
        {
            // The window may already be closed — do not disturb the polling.
        }

        _callWindow = null;
    }

    private static string Shorten(string? text, int limit = 60)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var single = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return single.Length <= limit ? single : single[..limit] + "…";
    }

    private async Task AnswerCallAsync()
    {
        try
        {
            var ok = await _services.Session.Calls.AnswerAsync().ConfigureAwait(true);
            LastNotification = ok ? Loc.T("Звонок принят на телефоне") : Loc.T("Не удалось принять звонок");
        }
        catch (Exception ex)
        {
            LastNotification = ex.Message;
        }
    }

    private async Task HangUpAsync()
    {
        try
        {
            var ok = await _services.Session.Calls.HangUpAsync().ConfigureAwait(true);
            LastNotification = ok ? Loc.T("Звонок завершён на телефоне") : Loc.T("Не удалось завершить звонок");

            if (ok && _outgoingWatching)
            {
                LastNotification = Loc.T("Звонок завершён");
                EndOutgoingCall(clearAlert: true);
                return;
            }

            if (ok && _alertFromCall)
            {
                _alertFromCall = false;
                _alertHold = false;
                SetAlert(false);
            }
        }
        catch (Exception ex)
        {
            LastNotification = ex.Message;
        }
    }

    private void Show(NotificationWindow window)
    {
        try
        {
            window.Opened += (_, _) => window.Activate();
            window.Closed += (_, _) => { };
            window.Show();
        }
        catch (Exception)
        {
            // If the window could not be shown (headless), the notification is still marked as shown.
        }
    }

    /// <summary>Manual check (used by the "Check notification" button in the tools).</summary>
    public void ShowTest()
    {
        LastNotification = Loc.T("Проверка уведомлений");
        SetAlert(true);
        NotificationShown?.Invoke(this, LastNotification);

        try
        {
            NotificationWindow.ForSms(Loc.T("Проверка"), Loc.T("Так выглядит уведомление о новом сообщении."))
                .Show();
        }
        catch (Exception)
        {
        }
    }

    public void Dispose()
    {
        _timer?.Stop();
        _alertResetTimer?.Stop();
        EndOutgoingCall(clearAlert: false);
    }
}
