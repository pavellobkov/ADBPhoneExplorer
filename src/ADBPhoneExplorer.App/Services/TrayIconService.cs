using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.App.ViewModels;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Services;

namespace ADBPhoneExplorer.App.Services;

/// <summary>
/// Icon in the notification area (system tray): colored when a phone is connected,
/// and black-and-white when there is no connection.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private static readonly Geometry PhoneGeometry = Geometry.Parse(
        "M8 3h8a2 2 0 012 2v14a2 2 0 01-2 2H8a2 2 0 01-2-2V5a2 2 0 012-2zm0 2v12h8V5H8zm3.5 13.5h1v1h-1z");

    private readonly AppServices _services;
    private readonly MainWindowViewModel _viewModel;

    private TrayIcon? _trayIcon;
    private WindowIcon? _connectedIcon;
    private WindowIcon? _disconnectedIcon;
    private WindowIcon? _alertIcon;
    private bool _alertActive;
    private string? _alertMessage;

    // What has already been sent to the tray: re-assigning the same values makes
    // Cinnamon/xapp re-request the icon over DBus (in the shell log — a stream of
    // "Icon or image seems out of sync" messages), and with a busy UI thread this hangs the desktop.
    private WindowIcon? _appliedIcon;
    private string? _appliedToolTip;
    private bool? _appliedAlert;

    public TrayIconService(AppServices services, MainWindowViewModel viewModel)
    {
        _services = services;
        _viewModel = viewModel;
    }

    /// <summary>Creates the icon and subscribes to connection state changes.</summary>
    public void Initialize()
    {
        if (_trayIcon is not null)
        {
            return;
        }

        _connectedIcon = CreateIcon(connected: true);
        _disconnectedIcon = CreateIcon(connected: false);
        _alertIcon = CreateIcon(connected: true, alert: true);

        _trayIcon = new TrayIcon
        {
            Icon = _disconnectedIcon,
            ToolTipText = Loc.T("ADB Phone Explorer — телефон не подключён"),
            IsVisible = true
        };

        BuildMenu();

        try
        {
            TrayIcon.SetIcons(Application.Current!, new TrayIcons { _trayIcon });
        }
        catch (Exception)
        {
            // In headless mode and in sessions without appindicator the tray is unavailable —
            // the application keeps working without the icon.
            _trayIcon = null;
            return;
        }

        // Connection events come from the ADB client's background threads, while TrayIcon is
        // a UI object: change it only through the dispatcher, otherwise Avalonia throws
        // «Call from invalid thread».
        _services.Session.StateChanged += (_, _) => PostUpdateState();
        Localizer.Instance.LanguageChanged += (_, _) => PostRebuildMenu();

        UpdateState();
    }

    /// <summary>Shows/hides the icon (the "Icon in the notification area" setting).</summary>
    public void SetEnabled(bool enabled)
    {
        if (_trayIcon is null)
        {
            if (enabled)
            {
                Initialize();
            }

            return;
        }

        _trayIcon.IsVisible = enabled;
    }

    /// <summary>Queues the icon update on the UI thread.</summary>
    private void PostUpdateState() => Dispatcher.UIThread.Post(UpdateState);

    /// <summary>Queues rebuilding of the icon menu on the UI thread.</summary>
    private void PostRebuildMenu() => Dispatcher.UIThread.Post(() =>
    {
        BuildMenu();
        UpdateState();
    });

    private void BuildMenu()
    {
        if (_trayIcon is null)
        {
            return;
        }

        var menu = new NativeMenu();

        var show = new NativeMenuItem(Loc.T("Показать окно"));
        show.Click += (_, _) => Dispatcher.UIThread.Post(ShowMainWindow);
        menu.Add(show);

        // The last notification (SMS or call) — visible in the icon menu.
        var last = new NativeMenuItem(Loc.T("Последнее уведомление"))
        {
            IsEnabled = false,
            Header = string.IsNullOrEmpty(_alertMessage)
                ? Loc.T("Последнее уведомление")
                : _alertMessage
        };
        menu.Add(last);

        menu.Add(new NativeMenuItemSeparator());

        var connect = new NativeMenuItem(Loc.T("Подключиться"));
        connect.Click += (_, _) => Dispatcher.UIThread.Post(async () =>
        {
            if (_viewModel.ConnectCommand.CanExecute(null))
            {
                await _viewModel.ConnectCommand.ExecuteAsync(null);
            }
        });
        menu.Add(connect);

        var disconnect = new NativeMenuItem(Loc.T("Отключиться"));
        disconnect.Click += (_, _) => Dispatcher.UIThread.Post(async () =>
        {
            if (_viewModel.DisconnectCommand.CanExecute(null))
            {
                await _viewModel.DisconnectCommand.ExecuteAsync(null);
            }
        });
        menu.Add(disconnect);

        menu.Add(new NativeMenuItemSeparator());

        var exit = new NativeMenuItem(Loc.T("Выход"));
        exit.Click += (_, _) =>
        {
            _services.SaveSettings();
            Environment.Exit(0);
        };
        menu.Add(exit);

        _trayIcon.Menu = menu;
    }

    private void ShowMainWindow()
    {
        var window = _services.MainWindow;
        if (window is null)
        {
            return;
        }

        window.Show();
        window.WindowState = WindowState.Normal;
        window.Activate();
    }

    /// <summary>
    /// Enables the "alert" icon mode (red) — for example, on an incoming call
    /// or a new message. The normal color comes back after the given time.
    /// </summary>
    public void SetAlert(bool active, string? message = null)
    {
        var nextMessage = !active ? null : string.IsNullOrWhiteSpace(message) ? _alertMessage : message;

        // Nothing changed — leave the tray alone (and do not pester the shell over DBus).
        if (active == _appliedAlert && string.Equals(nextMessage, _alertMessage, StringComparison.Ordinal))
        {
            return;
        }

        _alertActive = active;
        _alertMessage = nextMessage;

        UpdateState();

        // The notification text goes into the tooltip and into the icon menu.
        if (message is not null || !active)
        {
            PostRebuildMenu();
        }
    }

    /// <summary>The text of the last notification (for checks in the tools).</summary>
    public string? AlertMessage => _alertMessage;

    private void UpdateState()
    {
        if (_trayIcon is null)
        {
            return;
        }

        // In case of a call from outside the UI thread: switch to the dispatcher.
        if (!Dispatcher.UIThread.CheckAccess())
        {
            PostUpdateState();
            return;
        }

        try
        {
            var connected = _services.Session.State == ConnectionState.Connected;
            var nextIcon = _alertActive && connected
                ? _alertIcon
                : connected ? _connectedIcon : _disconnectedIcon;

            var device = _services.Session.Transport?.DisplayName;
            var nextToolTip = _alertActive && !string.IsNullOrEmpty(_alertMessage)
                ? _alertMessage
                : connected
                    ? Loc.T("ADB Phone Explorer — подключено: {0}", device ?? "Android")
                    : Loc.T("ADB Phone Explorer — телефон не подключён");

            if (!ReferenceEquals(nextIcon, _appliedIcon))
            {
                _appliedIcon = nextIcon;
                _trayIcon.Icon = nextIcon;
            }

            if (!string.Equals(nextToolTip, _appliedToolTip, StringComparison.Ordinal))
            {
                _appliedToolTip = nextToolTip;
                _trayIcon.ToolTipText = nextToolTip;
            }

            _appliedAlert = _alertActive;
        }
        catch (Exception)
        {
            // The icon is not a critical part: any problems with it must not crash the application.
        }
    }

    /// <summary>
    /// Draws a 32×32 icon: a rounded square and a phone outline.
    /// Connected — the skin's accent color, not connected — shades of grey.
    /// </summary>
    private WindowIcon CreateIcon(bool connected, bool alert = false)
    {
        const int size = 32;
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));

        var accent = alert
            ? Color.FromRgb(0xD3, 0x2F, 0x2F)
            : connected
                ? Color.Parse(_services.Skins.CurrentPalette.Accent)
                : Color.FromRgb(0x8A, 0x8A, 0x8A);

        var background = connected || alert
            ? new SolidColorBrush(accent)
            : new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));

        var glyph = new SolidColorBrush(connected || alert ? Colors.White : Color.FromRgb(0x55, 0x55, 0x55));
        var border = new Pen(new SolidColorBrush(accent), 1.4);

        using (var context = bitmap.CreateDrawingContext())
        {
            var rect = new Rect(1.5, 1.5, size - 3, size - 3);
            context.DrawRectangle(background, border, rect, 8, 8);

            // Draw the phone in a 24×24 coordinate system, scaled to 32×32.
            var scale = size / 24.0;
            using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            {
                // Center offset: the shape spans 6..18 in X and 3..21 in Y.
                using (context.PushTransform(Matrix.CreateTranslation(0, 0)))
                {
                    context.DrawGeometry(null, new Pen(glyph, 1.6), PhoneGeometry);
                }
            }
        }

        using var stream = new MemoryStream();
        bitmap.Save(stream);
        stream.Position = 0;
        return new WindowIcon(stream);
    }

    public void Dispose()
    {
        if (_trayIcon is not null)
        {
            _trayIcon.IsVisible = false;
            TrayIcon.SetIcons(Application.Current!, null);
            _trayIcon = null;
        }
    }
}
