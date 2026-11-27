using Avalonia.Controls;
using Avalonia.Threading;
using ADBPhoneExplorer.App.Views;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Services;

namespace ADBPhoneExplorer.App.Services;

/// <summary>
/// Следит за входящими звонками и сообщениями и показывает уведомления:
/// всплывающее окно в правом нижнем углу и красный значок в трее.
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

    public NotificationService(AppServices services)
    {
        _services = services;
    }

    /// <summary>Последнее уведомление (для журнала и тестов).</summary>
    public string? LastNotification { get; private set; }

    /// <summary>Уведомление показано (в трее горит красный значок).</summary>
    public bool IsAlertActive { get; private set; }

    public event EventHandler<string>? NotificationShown;

    /// <summary>Подключает значок трея (чтобы подсвечивать его красным).</summary>
    public void AttachTrayIcon(TrayIconService trayIcon) => _trayIcon = trayIcon;

    /// <summary>Запускает опрос входящих событий.</summary>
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

    /// <summary>Останавливает опрос (например, при отключении телефона).</summary>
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
            // 1. Реальное состояние звонка: пока телефон звонит, показываем окно с кнопками.
            await PollCallStateAsync().ConfigureAwait(true);

            var (calls, messages) = await monitor.PollAsync().ConfigureAwait(true);

            // В журнале появилась запись о входящем звонке — он уже завершился
            // (звонящий сбросил или разговор закончился), поэтому без кнопок управления.
            foreach (var call in calls)
            {
                var who = string.IsNullOrWhiteSpace(call.Name) ? call.Number ?? "?" : call.Name;
                Show(NotificationWindow.ForCall(call.Number, call.Name, showActions: false));

                LastNotification = Loc.T("Пропущенный звонок: {0}", who);
                SetAlert(true, LastNotification);
                NotificationShown?.Invoke(this, LastNotification);
            }

            // Новое сообщение: всплывающее окно + текст в подсказке значка трея.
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
            // Опрос — фон: ошибки не должны мешать работе приложения.
        }
        finally
        {
            _isPolling = false;
        }
    }

    /// <summary>
    /// Опрашивает состояние звонка. Пока телефон звонит — открыто окно «Взять трубку / Повесить трубку»,
    /// звонок завершился — окно закрывается само.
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
            // Один и тот же звонок не показываем повторно (пользователь мог закрыть окно).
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
            SetAlert(true, LastNotification);
            Show(_callWindow);
            NotificationShown?.Invoke(this, LastNotification);
            return;
        }

        // Звонок закончился (или его приняли на телефоне) — убираем окно звонка.
        if (previous is { IsRinging: true })
        {
            CloseCallWindow();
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
            // Окно могло уже закрыться — не мешаем опросу.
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
            // Если окно показать не удалось (headless), уведомление всё равно отмечено.
        }
    }

    /// <summary>Ручная проверка (используется кнопкой «Проверить уведомление» в инструментах).</summary>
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
