using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.App.ViewModels;
using ADBPhoneExplorer.Core.Models;

namespace ADBPhoneExplorer.App.Views;

public partial class MainWindow : Window
{
    private TrayIconService? _trayIcon;

    public MainWindow()
    {
        InitializeComponent();

        Opened += OnOpened;
        Closed += OnClosed;

        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnOpened(object? sender, EventArgs e)
    {
        // Пропорциональные колонки таблиц: звёздные ширины DataGrid опасны при ресайзах
        // (бесконечный цикл компоновки, зависание) — переводим их в пиксели.
        LayoutUpdated += OnFirstLayoutUpdated;

        var services = App.Services;

        // Значок окна — такой же, как в области уведомлений (символ телефона).
        Icon ??= services.Session.State == ADBPhoneExplorer.Core.Services.ConnectionState.Connected
            ? AppIcons.Colored
            : AppIcons.Gray;
        services.MainWindow = this;
        services.RegisterDialogs(new DialogService { Owner = this });

        // Восстанавливаем размер и позицию окна, если пользователь просил их запоминать.
        var behaviour = services.Settings.Behaviour;
        if (behaviour.RememberWindowPlacement)
        {
            if (behaviour.WindowWidth >= MinWidth && behaviour.WindowHeight >= MinHeight)
            {
                Width = behaviour.WindowWidth;
                Height = behaviour.WindowHeight;
            }

            // Позицию применяем, только если окно окажется в пределах видимой области.
            if (behaviour.WindowX != int.MinValue && behaviour.WindowY != int.MinValue)
            {
                var target = new Avalonia.PixelPoint(behaviour.WindowX, behaviour.WindowY);
                var screen = Screens.ScreenFromPoint(target) ?? Screens.Primary;

                if (screen is not null)
                {
                    var area = screen.WorkingArea;
                    var visible = target.X >= area.X - 50 && target.Y >= area.Y - 50 &&
                                  target.X < area.Right - 100 && target.Y < area.Bottom - 100;

                    if (visible)
                    {
                        Position = target;
                    }
                }
            }

            if (behaviour.WindowMaximized)
            {
                WindowState = WindowState.Maximized;
            }
        }

        if (DataContext is MainWindowViewModel viewModel)
        {
            // Копирование номера в буфер обмена выполняет окно (нужен TopLevel).
            viewModel.CopyToClipboardRequested += async (_, text) =>
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                var clipboard = Clipboard;
                if (clipboard is not null)
                {
                    await clipboard.SetTextAsync(text);
                }
            };

            if (behaviour.ShowTrayIcon)
            {
                _trayIcon = new TrayIconService(services, viewModel);
                _trayIcon.Initialize();

                // Уведомления подсвечивают значок красным.
                services.Notifications.AttachTrayIcon(_trayIcon);
            }

            services.Notifications.Start();
        }

        // Клик по строке таблицы открывает карточку контакта.
        if (this.FindControl<DataGrid>("ContactsGrid") is { } grid)
        {
            grid.AddHandler(PointerReleasedEvent, OnContactsPointerReleased, RoutingStrategies.Bubble);
        }
    }

    private void OnFirstLayoutUpdated(object? sender, EventArgs e)
    {
        LayoutUpdated -= OnFirstLayoutUpdated;
        DataGridColumnSizer.AttachAll(this);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _trayIcon?.Dispose();
        _trayIcon = null;
    }

    /// <summary>
    /// Клик по строке только выделяет контакт, карточка открывается двойным кликом
    /// (как в MyPhoneExplorer). Enter и кнопка «Карточка» тоже открывают карточку.
    /// </summary>
    private void OnContactsPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }

        if (DataContext is not MainWindowViewModel viewModel || viewModel.IsBusy)
        {
            return;
        }

        if (e.Source is not Visual source)
        {
            return;
        }

        var row = source.FindAncestorOfType<DataGridRow>();
        if (row?.DataContext is not Contact contact)
        {
            return;
        }

        viewModel.SelectedContact = contact;
    }

    /// <summary>Двойной клик по строке контакта открывает карточку.</summary>
    private async void OnCalendarDayDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (sender is Control { DataContext: CalendarDayCell cell } && DataContext is MainWindowViewModel vm)
        {
            await vm.AddEventOnCommand.ExecuteAsync(cell.Date);
        }
    }

    private async void OnFilesDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            await vm.Files.OpenAsync();
        }
    }

    private void OnContactsDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || viewModel.IsBusy)
        {
            return;
        }

        if (e.Source is not Visual source)
        {
            return;
        }

        var row = source.FindAncestorOfType<DataGridRow>();
        if (row?.DataContext is not Contact contact)
        {
            return;
        }

        viewModel.SelectedContact = contact;

        if (viewModel.OpenContactCardCommand.CanExecute(null))
        {
            e.Handled = true;
            viewModel.OpenContactCardCommand.Execute(null);
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        var services = App.Services;
        var behaviour = services.Settings.Behaviour;
        if (behaviour.RememberWindowPlacement)
        {
            behaviour.WindowMaximized = WindowState == WindowState.Maximized;

            if (WindowState == WindowState.Normal)
            {
                behaviour.WindowWidth = Width;
                behaviour.WindowHeight = Height;
                behaviour.WindowX = Position.X;
                behaviour.WindowY = Position.Y;
            }

            services.SaveSettings();
        }

        base.OnClosing(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            base.OnKeyDown(e);
            return;
        }

        switch (e.Key)
        {
            case Key.F5 when viewModel.RefreshCommand.CanExecute(null):
                viewModel.RefreshCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.Delete when viewModel.DeleteCommand.CanExecute(null):
                viewModel.DeleteCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.N when e.KeyModifiers.HasFlag(KeyModifiers.Control) &&
                            viewModel.AddContactCommand.CanExecute(null):
                viewModel.AddContactCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.K when e.KeyModifiers.HasFlag(KeyModifiers.Control) &&
                            viewModel.ConnectCommand.CanExecute(null):
                viewModel.ConnectCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.Enter when viewModel.OpenContactCardCommand.CanExecute(null) &&
                                !e.KeyModifiers.HasFlag(KeyModifiers.Control):
                viewModel.OpenContactCardCommand.Execute(null);
                e.Handled = true;
                break;
        }

        base.OnKeyDown(e);
    }

    // ------------------------------------------------------------ drag & drop --

    // Avalonia 11.3 объявила DataObject-API устаревшим в пользу DataTransfer,
    // но DataTransfer в этой версии ещё не даёт удобного доступа к файлам,
    // поэтому используем проверенный DataObject.
#pragma warning disable CS0618

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var hasFiles = e.Data.Contains(DataFormats.Files) && e.Data.GetFiles()?.Any() == true;
        e.DragEffects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        SetDropHintVisible(hasFiles);
    }

    private void OnDragLeave(object? sender, DragEventArgs e) => SetDropHintVisible(false);

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        SetDropHintVisible(false);

        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var paths = e.Data.GetFiles()?
            .Select(file => file.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .ToArray();

        if (paths is { Length: > 0 })
        {
            await viewModel.ImportFilesCommand.ExecuteAsync(paths);
        }
    }

    private void SetDropHintVisible(bool visible)
    {
        if (this.FindControl<Border>("DropHint") is { } hint)
        {
            hint.IsVisible = visible;
        }
    }

#pragma warning restore CS0618
}
