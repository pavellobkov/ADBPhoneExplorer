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

    public NotificationService(AppServices services)
    {
        _services = services;
    }

    /// <summary>The last notification (for the log and tests).</summary>
    public string? LastNotification { get; private set; }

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
        SetAlert(false);
    }

    private void SetAlert(bool active, string? message = null)
    {
        IsAlertActive = active;
        _trayIcon?.SetAlert(active, message);

        if (active)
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

            if (ok && _alertFromCall)
            {
                _alertFromCall = false;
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
    }
}
