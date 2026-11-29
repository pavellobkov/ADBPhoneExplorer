using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.App.ViewModels;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.App.Views;

public partial class MainWindow : Window
{
    private TrayIconService? _trayIcon;

    /// <summary>The user already confirmed closing the window (the dialog runs once).</summary>
    private bool _closeConfirmed;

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

    private async Task ConfirmCloseAsync()
    {
        try
        {
            var dialogs = App.Services.Dialogs;
            var confirmed = await dialogs.ConfirmAsync(
                Loc.T("Закрыть приложение?"),
                Loc.T("Закрыть ADB Phone Explorer или вернуться в программу? Уведомления о звонках и сообщениях перестанут приходить."),
                Loc.T("Закрыть"),
                Loc.T("Отмена")).ConfigureAwait(true);

            if (!confirmed)
            {
                return;
            }

            _closeConfirmed = true;
            Close();
        }
        catch (Exception)
        {
            // If the dialog cannot be shown, the window stays open — that is the safe choice.
        }
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        // Proportional table columns: DataGrid star widths are dangerous on resizes
        // (infinite layout cycle, hang) — so convert them to pixels.
        LayoutUpdated += OnFirstLayoutUpdated;

        var services = App.Services;

        // The window icon — the same as in the notification area (a phone symbol).
        services.Session.StateChanged += (_, _) =>
            Dispatcher.UIThread.Post(UpdateWindowIcon);
        UpdateWindowIcon();
        services.MainWindow = this;
        services.RegisterDialogs(new DialogService { Owner = this });

        // Restore the window size and position if the user asked for them to be remembered.
        var behaviour = services.Settings.Behaviour;
        if (behaviour.RememberWindowPlacement)
        {
            if (behaviour.WindowWidth >= MinWidth && behaviour.WindowHeight >= MinHeight)
            {
                Width = behaviour.WindowWidth;
                Height = behaviour.WindowHeight;
            }

            // Apply the position only if the window ends up within the visible area.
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
            // Copying the number to the clipboard is done by the window (TopLevel is needed).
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

                // Notifications highlight the icon in red.
                services.Notifications.AttachTrayIcon(_trayIcon);
            }

            services.Notifications.Start();
        }

        // The "File → Connect to phone" menu: the list of connected phones.
        if (DataContext is MainWindowViewModel deviceMenuViewModel)
        {
            deviceMenuViewModel.Devices.CollectionChanged += (_, _) => RebuildConnectDevicesMenu();
        }

        RebuildConnectDevicesMenu();

        // Contact table columns: applied from the settings (and refreshed after they are saved).
        services.SettingsChanged += (_, _) => Dispatcher.UIThread.Post(ApplyContactColumnVisibility);
        ApplyContactColumnVisibility();

        // Clicking a table row opens the contact card.
        if (this.FindControl<DataGrid>("ContactsGrid") is { } grid)
        {
            grid.AddHandler(PointerReleasedEvent, OnContactsPointerReleased, RoutingStrategies.Bubble);
        }
    }

    /// <summary>Applies the "which contact table columns to show" setting.</summary>
    private void ApplyContactColumnVisibility()
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var grid = this.FindControl<DataGrid>("ContactsGrid");
        if (grid is null)
        {
            return;
        }

        var hidden = (App.Services.Settings.Behaviour.HiddenContactColumns ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // Column indices: 0 — the star, 1..8 — the data.
        var keys = new[] { null, "name", "mobile", "mobile2", "home", "work", "email", "org", "source" };
        for (var columnIndex = 1; columnIndex < keys.Length && columnIndex < grid.Columns.Count; columnIndex++)
        {
            var key = keys[columnIndex];
            if (key is null)
            {
                continue;
            }

            grid.Columns[columnIndex].IsVisible = !hidden.Contains(key, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Rebuilds the "Select from connected…" submenu from the device list.</summary>
    private void RebuildConnectDevicesMenu()
    {
        var menu = this.FindControl<MenuItem>("ConnectDevicesMenu");
        if (menu is null || DataContext is not MainWindowViewModel menuViewModel)
        {
            return;
        }

        menu.Items.Clear();

        if (menuViewModel.Devices.Count == 0)
        {
            menu.Items.Add(new MenuItem
            {
                Header = Loc.T("Телефоны не найдены — проверьте кабель и отладку по USB"),
                IsEnabled = false
            });
            return;
        }

        foreach (var device in menuViewModel.Devices)
        {
            var item = new MenuItem { Header = device.Label };
            var choice = device;
            item.Click += async (_, _) => await menuViewModel.ConnectToDeviceAsync(choice);
            menu.Items.Add(item);
        }
    }

    /// <summary>Window icon color: colored with a connected phone, grey — without a connection.</summary>
    private void UpdateWindowIcon()
    {
        Icon = App.Services.Session.State == ADBPhoneExplorer.Core.Services.ConnectionState.Connected
            ? AppIcons.Colored
            : AppIcons.Gray;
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
    /// Clicking a row only selects the contact; the card opens on a double click
    /// (as in MyPhoneExplorer). Enter and the "Card" button also open the card.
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

    /// <summary>Double-clicking a contact row opens the card.</summary>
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

    /// <summary>
    /// Closing the window asks for confirmation (a click on the cross may be a mistake).
    /// "Exit" in the menu and in the tray bypass the question: they end the process directly.
    /// </summary>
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

        if (e.Cancel || _closeConfirmed)
        {
            return;
        }

        e.Cancel = true;
        _ = ConfirmCloseAsync();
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

    // Avalonia 11.3 deprecated the DataObject API in favor of DataTransfer,
    // but in this version DataTransfer does not yet give convenient access to files,
    // so we use the proven DataObject.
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
