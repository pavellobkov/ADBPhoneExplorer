using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.App.Views;

/// <summary>
/// A pop-up notification about an incoming call or message (in the spirit of MPE):
/// it appears in the bottom-right corner and closes by itself after a few seconds.
/// </summary>
public partial class NotificationWindow : Window
{
    private readonly DispatcherTimer _hideTimer;
    private Action? _onAnswer;
    private Action? _onHangUp;
    private Action? _onReset;

    public NotificationWindow()
    {
        InitializeComponent();

        SystemDecorations = SystemDecorations.BorderOnly;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Close();
        };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    /// <summary>Creates an incoming call notification with control buttons.</summary>
    public static NotificationWindow ForCall(
        string? number,
        string? name,
        Action? onAnswer = null,
        Action? onHangUp = null,
        bool showActions = true)
    {
        var window = new NotificationWindow();
        window.Title = showActions ? Loc.T("Входящий звонок") : Loc.T("Пропущенный звонок");
        window._onAnswer = onAnswer;
        window._onHangUp = onHangUp;
        window.Configure(
            window.Title,
            string.IsNullOrWhiteSpace(name) ? number ?? Loc.T("Неизвестный номер") : name,
            number ?? string.Empty,
            isCall: true,
            showActions: showActions);

        // For a call the window does not close by itself — we wait for the user's decision.
        window._hideTimer.Interval = showActions ? TimeSpan.FromSeconds(60) : TimeSpan.FromSeconds(9);
        return window;
    }

    /// <summary>
    /// Creates a window for an outgoing call that was placed from the application: it shows the
    /// number and a single "Reset" (hang up) button. The window does not close by itself —
    /// <see cref="ADBPhoneExplorer.App.Services.NotificationService"/> closes it when the call ends.
    /// </summary>
    public static NotificationWindow ForOutgoingCall(string? number, string? name, Action? onReset = null)
    {
        var window = new NotificationWindow();
        window.Title = Loc.T("Исходящий звонок");
        window._onReset = onReset;
        window.Configure(
            window.Title,
            string.IsNullOrWhiteSpace(name) ? number ?? Loc.T("Неизвестный номер") : name,
            number ?? string.Empty,
            isCall: true,
            showActions: false);

        // The call is watched from the computer: the window stays until the conversation ends.
        window._hideTimer.Interval = TimeSpan.FromMinutes(10);
        return window;
    }

    /// <summary>Shows the "Reset" button of an outgoing call.</summary>
    private void ShowOutgoingButtons()
    {
        this.FindControl<StackPanel>("OutgoingButtons")!.IsVisible = true;
    }

    private void OnReset(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _onReset?.Invoke();
    }

    /// <summary>Shows the call control buttons.</summary>
    private void ShowCallButtons()
    {
        this.FindControl<StackPanel>("CallButtons")!.IsVisible = true;
    }

    private void OnAnswer(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _onAnswer?.Invoke();
        _hideTimer.Stop();
        Close();
    }

    private void OnHangUp(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _onHangUp?.Invoke();
        _hideTimer.Stop();
        Close();
    }

    /// <summary>Called by the notification service when the conversation is over.</summary>
    public void CloseQuietly()
    {
        _hideTimer.Stop();
        Close();
    }

    private void OnCloseNotification(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _hideTimer.Stop();
        Close();
    }

    /// <summary>Creates a new message notification.</summary>
    public static NotificationWindow ForSms(string? address, string? body)
    {
        var window = new NotificationWindow();
        window.Title = Loc.T("Новое сообщение");
        window.Configure(
            Loc.T("Новое сообщение"),
            address ?? Loc.T("Неизвестный номер"),
            body ?? string.Empty,
            isCall: false);
        return window;
    }

    private void Configure(string title, string headline, string details, bool isCall, bool showActions = true)
    {
        this.FindControl<TextBlock>("TitleText")!.Text = title;
        this.FindControl<TextBlock>("HeadlineText")!.Text = headline;
        this.FindControl<TextBlock>("DetailsText")!.Text = details;
        this.FindControl<Avalonia.Controls.Shapes.Path>("IconPath")!.Data = Avalonia.Media.Geometry.Parse(
            isCall
                ? "M6.6 3h3l1.7 4.2-2 1.5a12.5 12.5 0 006 6l1.5-2L21 14.4v3a2.6 2.6 0 01-2.9 2.6C10.2 19.2 4.8 13.8 4 5.9A2.6 2.6 0 016.6 3z"
                : "M4 4h16a1 1 0 011 1v10a1 1 0 01-1 1H9l-5 4v-4a1 1 0 01-1-1V5a1 1 0 011-1z");

        Opened += (_, _) =>
        {
            PositionBottomRight(this);
            _hideTimer.Start();

            if (isCall && showActions)
            {
                ShowCallButtons();
            }

            if (isCall && !showActions && _onReset is not null)
            {
                ShowOutgoingButtons();
            }
        };
    }

    /// <summary>Positions the window in the bottom-right corner of the work area.</summary>
    private static void PositionBottomRight(Window window)
    {
        var screen = window.Screens.Primary ?? window.Screens.All.FirstOrDefault();
        if (screen is null)
        {
            return;
        }

        var area = screen.WorkingArea;
        var scaling = screen.Scaling <= 0 ? 1 : screen.Scaling;
        var width = (int)(window.Width * scaling);
        var height = (int)(window.Height * scaling);

        window.Position = new Avalonia.PixelPoint(
            Math.Max(area.X, area.Right - width - 16),
            Math.Max(area.Y, area.Bottom - height - 16));
    }
}
