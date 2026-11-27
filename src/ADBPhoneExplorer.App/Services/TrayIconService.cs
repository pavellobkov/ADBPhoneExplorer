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
/// Значок в области уведомлений (системный трей): цветной, когда телефон подключён,
/// и чёрно-белый, когда связи нет.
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

    public TrayIconService(AppServices services, MainWindowViewModel viewModel)
    {
        _services = services;
        _viewModel = viewModel;
    }

    /// <summary>Создаёт значок и подписывается на изменения состояния соединения.</summary>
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
            // В headless-режиме и в сессиях без appindicator трей недоступен —
            // приложение продолжает работать без значка.
            _trayIcon = null;
            return;
        }

        // События соединения приходят из фоновых потоков ADB-клиента, а TrayIcon —
        // объект UI: любые изменения только через диспетчер, иначе Avalonia выбрасывает
        // «Call from invalid thread».
        _services.Session.StateChanged += (_, _) => PostUpdateState();
        Localizer.Instance.LanguageChanged += (_, _) => PostRebuildMenu();

        UpdateState();
    }

    /// <summary>Показывает/скрывает значок (настройка «Значок в области уведомлений»).</summary>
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

    /// <summary>Ставит обновление значка в очередь UI-потока.</summary>
    private void PostUpdateState() => Dispatcher.UIThread.Post(UpdateState);

    /// <summary>Ставит пересборку меню значка в очередь UI-потока.</summary>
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

        // Последнее уведомление (SMS или звонок) — видно в меню значка.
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
    /// Включает «тревожный» режим значка (красный) — например, при входящем звонке
    /// или новом сообщении. Через заданное время возвращается обычный цвет.
    /// </summary>
    public void SetAlert(bool active, string? message = null)
    {
        _alertActive = active;

        if (!string.IsNullOrWhiteSpace(message))
        {
            _alertMessage = message;
        }

        if (!active)
        {
            _alertMessage = null;
        }

        UpdateState();

        // Текст уведомления попадает во всплывающую подсказку и в меню значка.
        if (message is not null || !active)
        {
            PostRebuildMenu();
        }
    }

    /// <summary>Текст последнего уведомления (для проверок в инструментах).</summary>
    public string? AlertMessage => _alertMessage;

    private void UpdateState()
    {
        if (_trayIcon is null)
        {
            return;
        }

        // На случай вызова не из UI-потока: переключаемся на диспетчер.
        if (!Dispatcher.UIThread.CheckAccess())
        {
            PostUpdateState();
            return;
        }

        try
        {
            var connected = _services.Session.State == ConnectionState.Connected;
            _trayIcon.Icon = _alertActive && connected
                ? _alertIcon
                : connected ? _connectedIcon : _disconnectedIcon;

            var device = _services.Session.Transport?.DisplayName;
            _trayIcon.ToolTipText = _alertActive && !string.IsNullOrEmpty(_alertMessage)
                ? _alertMessage
                : connected
                    ? Loc.T("ADB Phone Explorer — подключено: {0}", device ?? "Android")
                    : Loc.T("ADB Phone Explorer — телефон не подключён");
        }
        catch (Exception)
        {
            // Значок — не критичная часть: любые проблемы с ним не должны ронять приложение.
        }
    }

    /// <summary>
    /// Рисует значок 32×32: скруглённый квадрат и контур телефона.
    /// Подключено — акцентный цвет скина, не подключено — оттенки серого.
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

            // Телефон рисуем в системе координат 24×24, масштабируя под 32×32.
            var scale = size / 24.0;
            using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            {
                // Смещение центра: фигура занимает 6..18 по X и 3..21 по Y.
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
