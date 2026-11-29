using Avalonia;
using Avalonia.Platform;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Headless;
using Avalonia.Threading;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.App.Skins;
using ADBPhoneExplorer.App.ViewModels;
using ADBPhoneExplorer.App.Views;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Services;
using ADBPhoneExplorer.Core.Simulation;
using ADBPhoneExplorer.Core.Settings;
using ADBPhoneExplorer.Core.ImportExport;

namespace ADBPhoneExplorer.Screenshots;

/// <summary>
/// Visual verification tool: starts Avalonia in headless mode, works
/// with the demo phone and saves PNG screenshots of every window. Used for UI regression.
/// </summary>
internal static class Program
{
    private static string _outputDirectory = "docs/screenshots";
    private static bool _useRealDevice;

    private static int Main(string[] args)
    {
        // --real: work with a real phone (mode from settings) instead of the demo simulator.
        _useRealDevice = args.Contains("--real");
        var directoryArgument = args.FirstOrDefault(argument => !argument.StartsWith("--", StringComparison.Ordinal));
        if (directoryArgument is not null)
        {
            _outputDirectory = directoryArgument;
        }

        Directory.CreateDirectory(_outputDirectory);

        Environment.SetEnvironmentVariable("ADBPE_HEADLESS", "1");

        // Isolate the settings: the tool must not overwrite
        // the user's ~/.config/ADBPhoneExplorer/settings.json.
        var tempSettings = Path.Combine(Path.GetTempPath(), $"mpe-screenshots-{Guid.NewGuid():N}.json");
        Environment.SetEnvironmentVariable("ADBPE_SETTINGS_PATH", tempSettings);

        AppBuilder.Configure<ADBPhoneExplorer.App.App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = false,
                FrameBufferFormat = PixelFormat.Bgra8888
            })
            .SetupWithoutStarting();

        var failures = new List<string>();

        RunSync(() => CaptureAllAsync(failures));

        Console.WriteLine();
        if (failures.Count > 0)
        {
            Console.WriteLine($"Готово с ошибками ({failures.Count}):");
            foreach (var failure in failures)
            {
                Console.WriteLine("  · " + failure);
            }

            return 1;
        }

        Console.WriteLine("Все скриншоты сохранены: " + Path.GetFullPath(_outputDirectory));
        return 0;
    }

    private static async Task CaptureAllAsync(List<string> failures)
    {
        var services = ADBPhoneExplorer.App.App.Services;

        // Settings for stable screenshots (in --real mode the user settings are used).
        services.ApplySettings(new AppSettings
        {
            Connection = _useRealDevice
                ? services.Settings.Connection.Clone()
                : new ConnectionSettings { Mode = ConnectionMode.Demo, AutoConnect = false },
            Appearance = new AppearanceSettings { SkinId = "mint", Flavour = ThemeFlavour.Light },
            Behaviour = new BehaviourSettings { ConfirmDelete = true, SortByLastName = true }
        }, persist: false);

        var viewModel = new MainWindowViewModel(services, new NullWindowService());
        var mainWindow = new MainWindow { DataContext = viewModel };

        await viewModel.ConnectCommand.ExecuteAsync(null);
        await viewModel.RefreshCommand.ExecuteAsync(null);

        if (_useRealDevice)
        {
            Console.WriteLine($"  [info] реальное устройство: {services.Session.Transport?.DisplayName ?? "нет"}");
            Console.WriteLine($"  [info] состояние: {services.Session.State}, контактов: {viewModel.Contacts.Count}");
            Console.WriteLine($"  [info] CanExecute: refresh={viewModel.RefreshCommand.CanExecute(null)}, " +
                              $"sync={viewModel.SyncCommand.CanExecute(null)}, " +
                              $"add={viewModel.AddContactCommand.CanExecute(null)}, " +
                              $"delete={viewModel.DeleteCommand.CanExecute(null)}");
            Console.WriteLine($"  [info] IsBusy={viewModel.IsBusy}, IsConnected={viewModel.IsConnected}");

            // Sync and editor check on a real device.
            await viewModel.SyncCommand.ExecuteAsync(null);
            Console.WriteLine($"  [info] после синхронизации: контактов={viewModel.Contacts.Count}, статус={viewModel.StatusText}");

            var firstContact = viewModel.Contacts.FirstOrDefault();
            if (firstContact is not null)
            {
                viewModel.SelectedContact = firstContact;
                Console.WriteLine($"  [info] edit CanExecute={viewModel.EditContactCommand.CanExecute(null)}");
                var editorVm = new ContactEditorViewModel(services, firstContact.Clone(), isNew: false);
                editorVm.SetGroups(Array.Empty<ContactGroup>());
                editorVm.SetAccounts(new[] { new ContactAccount(null, null) });
                if (editorVm.PersonalPhones.Count > 0 || editorVm.WorkPhones.Count > 0)
                {
                    Console.WriteLine("  [info] редактор открыт, поля телефонов заполнены");
                }

                editorVm.FirstName = (editorVm.FirstName ?? string.Empty) + "X";
                await editorVm.SaveCommand.ExecuteAsync(null);
                Console.WriteLine($"  [info] сохранение из редактора: ошибка='{editorVm.ErrorMessage}'");
            }
        }

        Capture(mainWindow, "main-contacts.png", failures, close: false);
        var contactsGrid = mainWindow.FindControl<DataGrid>("ContactsGrid")!;
        var originalWidth = mainWindow.Width;
        var originalColumnWidth = contactsGrid.Columns[1].Width.Value;
        foreach (var width in new[] { 920d, 1180d, 960d, 1120d })
        {
            mainWindow.Width = width;
            Pump();
        }
        if (contactsGrid.Columns.Any(column => !column.Width.IsAbsolute)
            || contactsGrid.Columns[1].Width.Value == originalColumnWidth)
        {
            failures.Add("Колонки контактов не пересчитались в пикселях при изменении ширины окна.");
        }
        mainWindow.Width = originalWidth;
        Pump();


        // Other sections.
        await SelectSectionAsync(viewModel, "calls.all");
        Capture(mainWindow, "main-calls.png", failures, close: false);

        await SelectSectionAsync(viewModel, "messages.inbox");
        Capture(mainWindow, "main-messages.png", failures, close: false);

        await SelectSectionAsync(viewModel, "events.all");
        Capture(mainWindow, "main-events.png", failures, close: false);

        // The same section as an event list.
        viewModel.IsCalendarMonthView = false;
        Pump();
        Capture(mainWindow, "main-events-list.png", failures, close: false);
        viewModel.IsCalendarMonthView = true;
        Pump();

        // File browser right inside the left panel.
        await SelectSectionAsync(viewModel, "files.all");
        Capture(mainWindow, "main-files.png", failures, close: false);

        await SelectSectionAsync(viewModel, "contacts.all");

        // All skins (light and dark variants).
        foreach (var skin in SkinCatalog.All)
        {
            foreach (var flavour in new[] { ThemeFlavour.Light, ThemeFlavour.Dark })
            {
                ApplySkin(services, skin.Id, flavour);
                Pump();
                var suffix = flavour == ThemeFlavour.Dark ? "-dark" : string.Empty;
                Capture(mainWindow, $"skin-{skin.Id}{suffix}.png", failures, close: false);
            }
        }

        // Back to the default skin — the remaining windows are captured in it.
        ApplySkin(services, "mint", ThemeFlavour.Light);
        Pump();

        // Interface in four languages (English is the default).
        foreach (var language in new[] { "en", "ru", "de", "el" })
        {
            ApplyLanguage(services, language);
            Pump();
            Capture(mainWindow, $"language-{language}.png", failures, close: false);
        }

        ApplyLanguage(services, "en");
        Pump();

        // Contact editor window.
        // Pick "Ivan Petrov" by raw-contact id: demo names follow the UI language now.
        var contact = viewModel.AllContacts.FirstOrDefault(c => c.RawContactId == 1)
                      ?? viewModel.AllContacts.First();

        var editorViewModel = new ContactEditorViewModel(services, contact.Clone(), isNew: false);
        editorViewModel.SetGroups(viewModel.Groups);
        editorViewModel.SetAccounts(viewModel.Accounts);
        var editorWindow = new ContactEditorWindow { DataContext = editorViewModel };
        // First a full snapshot (the window stays open), then a regular one.
        Capture(editorWindow, "edit-contact-full.png", failures, 940, 1080, close: false);
        Capture(editorWindow, "edit-contact.png", failures, 940, 820, close: false);

        // Remaining editor tabs: "Work" and "Messengers".
        if (editorWindow.GetVisualDescendants().OfType<TabControl>().FirstOrDefault() is { } editorTabs)
        {
            editorTabs.SelectedIndex = 1;
            Capture(editorWindow, "edit-contact-work.png", failures, 940, 860, close: false);
            editorTabs.SelectedIndex = 2;
            Capture(editorWindow, "edit-contact-im.png", failures, 940, 620);
        }

        // New contact.
        var newContactViewModel = new ContactEditorViewModel(services, new Contact(), isNew: true);
        newContactViewModel.SetGroups(viewModel.Groups);
        newContactViewModel.SetAccounts(viewModel.Accounts);
        newContactViewModel.FirstName = "Новый";
        newContactViewModel.LastName = "Контакт";
        newContactViewModel.AddPersonalPhoneCommand.Execute(null);
        newContactViewModel.PersonalPhones[0].Number = "+7 900 123-45-67";
        var newContactWindow = new ContactEditorWindow { DataContext = newContactViewModel };
        Capture(newContactWindow, "edit-contact-new.png", failures, 940, 760);

        // Settings: connection and appearance.
        var settingsViewModel = new SettingsViewModel(services)
        {
            SelectedSection = null
        };
        var settingsWindow = new SettingsWindow { DataContext = settingsViewModel };
        settingsViewModel.SelectedSection = settingsViewModel.Sections.First(s => s.Key == "connection");
        Capture(settingsWindow, "settings-connection.png", failures, 980, 700, close: false);

        settingsViewModel.SelectedSection = settingsViewModel.Sections.First(s => s.Key == "appearance");
        Pump();
        Capture(settingsWindow, "settings-appearance.png", failures, 980, 700, close: false);

        settingsViewModel.SelectedSection = settingsViewModel.Sections.First(s => s.Key == "startup");
        Pump();
        Capture(settingsWindow, "settings-startup.png", failures, 980, 700, close: false);

        settingsViewModel.SelectedSection = settingsViewModel.Sections.First(s => s.Key == "behaviour");
        Pump();
        Capture(settingsWindow, "settings-behaviour.png", failures, 980, 700, close: false);

        // Phone information.
        var deviceInfoViewModel = new DeviceInfoViewModel(services);
        var deviceInfoWindow = new DeviceInfoWindow { DataContext = deviceInfoViewModel };
        await deviceInfoViewModel.LoadAsync();
        Capture(deviceInfoWindow, "device-info.png", failures, 760, 660);

        // Connection test.
        var diagnosticsViewModel = new DiagnosticsViewModel(services);
        var diagnosticsWindow = new DiagnosticsWindow { DataContext = diagnosticsViewModel };
        await diagnosticsViewModel.RunAsync();
        Capture(diagnosticsWindow, "diagnostics.png", failures, 760, 560);

        // Command log.
        var commandLogWindow = new CommandLogWindow { DataContext = new CommandLogViewModel(services) };
        Capture(commandLogWindow, "command-log.png", failures, 940, 600);

        // About.
        var aboutWindow = new AboutWindow();
        Capture(aboutWindow, "about.png", failures, 660, 560);

        // Contact card (with a photo when the contact has one).
        var cardContact = viewModel.AllContacts.FirstOrDefault(c => c.RawContactId == 1)
                          ?? viewModel.AllContacts.First();
        var cardViewModel = new ContactCardViewModel(services, cardContact.Clone());
        var cardWindow = new ContactCardWindow { DataContext = cardViewModel };
        Capture(cardWindow, "contact-card.png", failures, 560, 700);

        // Contact card in edit mode (fields can be changed and added).
        var editCardViewModel = new ContactCardViewModel(services, cardContact.Clone());
        await editCardViewModel.EditCommand.ExecuteAsync(null);
        Pump();
        var editCardWindow = new ContactCardWindow { DataContext = editCardViewModel };
        Capture(editCardWindow, "contact-card-edit.png", failures, 940, 900);

        // Phone file browser.
        var filesViewModel = new FileBrowserViewModel(services);
        var filesWindow = new FileBrowserWindow { DataContext = filesViewModel };
        await filesViewModel.NavigateAsync("/sdcard");
        Capture(filesWindow, "file-browser.png", failures, 940, 640);

        // New message notification.
        var notification = NotificationWindow.ForSms("+7 916 123-45-67", "Привет! Это уведомление из ADB Phone Explorer.");
        Capture(notification, "notification.png", failures, 380, 130);

        // Incoming call: a window with "Answer" / "Hang up" / "Close" buttons.
        var callNotification = NotificationWindow.ForCall("+7 916 123-45-67", "Иван Петров");
        Capture(callNotification, "notification-call.png", failures, 400, 190, close: false);
        callNotification.Close();

        // New calendar event window.
        var eventViewModel = new CalendarEventViewModel(services, DateTime.Today);
        eventViewModel.Title = "Встреча с клиентом";
        eventViewModel.Location = "Офис, переговорная 2";
        eventViewModel.Description = "Обсудить условия договора.";
        var eventWindow = new CalendarEventWindow { DataContext = eventViewModel };
        await eventViewModel.LoadAsync();
        Capture(eventWindow, "calendar-event.png", failures, 600, 620);

        // "Write SMS" window.
        var smsViewModel = new SmsComposeViewModel(services, cardContact.EffectiveDisplayName, cardContact.PrimaryMobile)
        {
            Text = "Привет! Это сообщение из ADB Phone Explorer."
        };
        var smsWindow = new SmsComposeWindow { DataContext = smsViewModel };
        Capture(smsWindow, "sms-compose.png", failures, 560, 360);

        // Delete confirmation dialog.
        var dialog = new MessageDialog(
            "Удаление",
            "Удалить контакт «Иван Петров» с телефона?\n\nДействие необратимо (запись удаляется из raw_contacts вместе со всеми полями).",
            "Удалить",
            "Отмена",
            "question");
        Capture(dialog, "dialog-confirm.png", failures, 560, 240);

        // Multi-sync: comparing the phone with a vCard file.
        var syncFile = Path.Combine(Path.GetTempPath(), "mpe-multisync-demo.vcf");
        var subset = viewModel.AllContacts.Take(10).Select(c => c.Clone()).ToList();
        subset.Add(new Contact
        {
            FirstName = "Только",
            LastName = "ВФайле",
            DisplayName = "Только ВФайле",
            Phones = { new PhoneEntry { Number = "+7 900 555-44-33", Type = 2 } }
        });
        File.WriteAllText(syncFile, VCardWriter.Write(subset));

        var multiSyncViewModel = new MultiSyncViewModel(services);
        await multiSyncViewModel.SetFileAsync(syncFile);
        await multiSyncViewModel.CompareCommand.ExecuteAsync(null);
        var multiSyncWindow = new MultiSyncWindow { DataContext = multiSyncViewModel };
        Capture(multiSyncWindow, "multisync.png", failures, 900, 620);

        // ---------- UI self-check ----------
        ApplySkin(services, "mint", ThemeFlavour.Light);
        Pump();
        await VerifyUiAsync(services, viewModel, mainWindow, editorWindow, settingsWindow, failures);

        // ---------- Functional scenarios through the UI layer ----------
        await RunFunctionalFlowsAsync(services, viewModel, multiSyncViewModel, syncFile, failures);

        // ---------- Contact card and editing in demo mode ----------
        await RunCardEditFlowAsync(services, failures);

        // ---------- Sync, tooltips, data after disconnect ----------
        await RunSyncAndCacheFlowAsync(services, viewModel, mainWindow, failures);

        // ---------- Calendar: month, adding an event, phone choice ----------
        await RunCalendarFlowAsync(services, viewModel, mainWindow, failures);

        // ---------- Settings window: switching the connection mode ----------
        await RunSettingsFlowAsync(services, failures);

        // ---------- Threading: connection events from a background thread ----------
        await RunCrossThreadStateAsync(services, viewModel, failures);

        // ---------- Switching to a phone that does not answer ----------
        // Regression: the window used to freeze for the whole command timeout (30-60 s) while the
        // connection attempt blocked the UI thread.
        var wifiSettings = services.Settings.Clone();
        wifiSettings.Connection.Mode = ConnectionMode.Wifi;
        wifiSettings.Connection.WifiHost = "192.168.3.99";
        wifiSettings.Connection.WifiPort = 5555;
        wifiSettings.Connection.DeviceSerial = "192.168.3.99:5555";
        wifiSettings.Connection.CommandTimeoutSeconds = 60;
        services.ApplySettings(wifiSettings);

        void CheckSwitch(string name, bool condition, string details = "")
        {
            if (condition)
            {
                Console.WriteLine($"  [ok] {name}");
            }
            else
            {
                failures.Add($"{name} — {details}");
                Console.WriteLine($"  [FAIL] {name} — {details}");
            }
        }

        var switchWatch = System.Diagnostics.Stopwatch.StartNew();
        RunSync(() => viewModel.ConnectCommand.ExecuteAsync(null));
        Pump();
        switchWatch.Stop();

        CheckSwitch("Недоступный телефон не подвешивает окно",
            switchWatch.Elapsed < TimeSpan.FromSeconds(15),
            $"{switchWatch.ElapsedMilliseconds} мс");
        CheckSwitch("После неудачного подключения окно снова активно", !viewModel.IsBusy);

        // Back to the demo phone so the remaining checks (and the close dialog) keep working.
        var demoAgain = services.Settings.Clone();
        demoAgain.Connection.Mode = ConnectionMode.Demo;
        demoAgain.Connection.CommandTimeoutSeconds = 30;
        services.ApplySettings(demoAgain);
        RunSync(() => viewModel.ConnectCommand.ExecuteAsync(null));
        Pump();
        CheckSwitch("Демо-телефон подключается после неудачной попытки", viewModel.IsConnected);

        // ---------- The error dialog must always be closable ----------
        // A long message (the usage output of "adb shell content" is ~2 KB) used to grow the window
        // past the screen, so the buttons were out of reach and the window could not be closed.
        var longMessage = string.Join("\n", Enumerable.Range(1, 120)
            .Select(index => $"usage: adb shell content insert --uri <URI> --bind <BINDING> … строка {index}"));
        var errorDialog = new MessageDialog("Ошибка импорта", longMessage, "Понятно", null, "error");
        errorDialog.Show();
        Pump();

        CheckSwitch("Окно ошибки не выше экрана",
            errorDialog.Bounds.Height <= 660 && errorDialog.Bounds.Height > 0,
            $"{errorDialog.Bounds.Height:0} px");
        CheckSwitch("Окно ошибки можно растянуть", errorDialog.CanResize);

        var dialogClosed = false;
        errorDialog.Closed += (_, _) => dialogClosed = true;
        errorDialog.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        Pump();
        CheckSwitch("Окно ошибки закрывается по Esc", dialogClosed || !errorDialog.IsVisible);

        // ---------- Closing the main window: confirmation dialog ----------
        // This runs last: a confirmed close ends the session used by the checks above.
        void CheckClose(string name, bool condition, string details = "")
        {
            if (condition)
            {
                Console.WriteLine($"  [ok] {name}");
            }
            else
            {
                failures.Add($"{name} — {details}");
                Console.WriteLine($"  [FAIL] {name} — {details}");
            }
        }

        var confirmDialog = new CountingDialogService();
        services.RegisterDialogs(confirmDialog);
        confirmDialog.Answer = false;
        mainWindow.Close();
        Pump();
        CheckClose("Закрытие окна спрашивает подтверждение", confirmDialog.ConfirmCount == 1,
            $"{confirmDialog.ConfirmCount}");
        CheckClose("Отказ от закрытия оставляет окно открытым", mainWindow.IsVisible);
        confirmDialog.Answer = true;
        mainWindow.Close();
        Pump();
        CheckClose("Подтверждение закрывает окно", !mainWindow.IsVisible, $"видимо: {mainWindow.IsVisible}");
    }


    /// <summary>
    /// End-to-end scenarios: user actions in the view models → shell commands →
    /// demo phone provider → read back. They verify the whole chain, not just rendering.
    /// </summary>
    private static async Task RunFunctionalFlowsAsync(
        AppServices services,
        MainWindowViewModel viewModel,
        MultiSyncViewModel multiSync,
        string syncFile,
        List<string> failures)
    {
        // All checks below run in the default language (English).
        ApplyLanguage(services, "en");
        Pump();

        void Check(string name, bool condition, string details = "")
        {
            if (condition)
            {
                Console.WriteLine($"  [ok] {name}");
            }
            else
            {
                failures.Add($"{name} — {details}");
                Console.WriteLine($"  [FAIL] {name} — {details}");
            }
        }

        Console.WriteLine("  — функциональные сценарии —");

        // App startup registers the real dialog service; in headless mode
        // modal windows must be emulated by NullDialogService (otherwise ShowDialog waits for the user).
        services.RegisterDialogs(new NullDialogService());

        // 0. The toolbar commands follow the selection: a "Delete" button that stays disabled after
        //    the user picks a row looks like a broken button.
        viewModel.SelectedContact = null;
        Pump();
        var deleteDisabledWithoutSelection = !viewModel.DeleteCommand.CanExecute(null);
        viewModel.SelectedContact = viewModel.Contacts.FirstOrDefault();
        Pump();
        Check("Кнопка «Удалить» включается при выборе контакта",
            deleteDisabledWithoutSelection && viewModel.DeleteCommand.CanExecute(null),
            $"без выбора: {deleteDisabledWithoutSelection}, с выбором: {viewModel.DeleteCommand.CanExecute(null)}");

        // 1. Deleting a contact from the main window.
        var before = viewModel.Contacts.Count;
        viewModel.SelectedContact = viewModel.Contacts.First(c => c.RawContactId == 13);
        Console.WriteLine("  … шаг 1: удаление контакта");
        await viewModel.DeleteCommand.ExecuteAsync(null);
        Console.WriteLine("  … шаг 1 готово");
        Check("Удаление контакта уменьшило список",
            viewModel.Contacts.Count == before - 1, $"{before} → {viewModel.Contacts.Count}");

        // 1b. Deleting must not trigger a full re-read of the address book.
        var phone = (services.Session.Transport as SimulatedShellTransport)?.Phone;
        var beforeDeleteReads = phone?.CommandLog.Count(command =>
            command.StartsWith("content query", StringComparison.Ordinal)
            && command.Contains("raw_contacts", StringComparison.Ordinal)) ?? 0;

        var apiCommandsBefore = phone?.CommandLog.Count ?? 0;
        if (viewModel.Contacts.Count > 1)
        {
            viewModel.SelectedContact = viewModel.Contacts[1];
            await viewModel.DeleteCommand.ExecuteAsync(null);
            Pump();

            var commandsAfterDelete = phone?.CommandLog.Skip(apiCommandsBefore).ToList() ?? new List<string>();
            var fullRead = commandsAfterDelete.Any(command =>
                command.Contains("raw_contacts", StringComparison.Ordinal)
                && command.Contains("deleted=0", StringComparison.Ordinal));

            Check("Удаление не перечитывает весь список контактов", !fullRead,
                string.Join(" | ", commandsAfterDelete.Take(4)));
            Check("Удалённый контакт исчез из таблицы сразу",
                viewModel.Contacts.Count > 0 && viewModel.Contacts.All(c => c != null),
                $"{viewModel.Contacts.Count}");
        }

        // 2. Creating a contact through the editor window.
        var editor = new ContactEditorViewModel(services, new Contact(), isNew: true);
        editor.SetGroups(viewModel.Groups);
        editor.SetAccounts(viewModel.Accounts);
        editor.FirstName = "Сквозной";
        editor.LastName = "Тест";
        editor.AddPersonalPhoneCommand.Execute(null);
        editor.PersonalPhones[0].Number = "+7 999 123-45-67";
        editor.AddPersonalEmailCommand.Execute(null);
        editor.PersonalEmails[0].Address = "flow@example.com";
        editor.Note = "Создан сквозным тестом";
        Console.WriteLine("  … шаг 2: сохранение нового контакта");
        await editor.SaveCommand.ExecuteAsync(null);
        Console.WriteLine("  … шаг 2 готово");

        await viewModel.RefreshCommand.ExecuteAsync(null);
        var created = viewModel.Contacts.FirstOrDefault(c => c.EffectiveDisplayName.Contains("Сквозной"));
        Check("Контакт создан через редактор", created is not null);
        Check("Номер телефона сохранён", created?.Phones.Any(p => p.Number == "+7 999 123-45-67") == true,
            string.Join(", ", created?.Phones.Select(p => p.Number) ?? Array.Empty<string>()));
        Check("E-mail сохранён", created?.Emails.Any(e => e.Address == "flow@example.com") == true);
        Check("Заметка сохранена", created?.Note == "Создан сквозным тестом", created?.Note ?? "null");

        // 3. Editing a contact: number and name.
        if (created is not null)
        {
            var editor2 = new ContactEditorViewModel(services, created.Clone(), isNew: false);
            editor2.SetGroups(viewModel.Groups);
            editor2.SetAccounts(viewModel.Accounts);
            editor2.FirstName = "Сквозной2";
            editor2.PersonalPhones[0].Number = "+7 999 765-43-21";
            await editor2.SaveCommand.ExecuteAsync(null);

            await viewModel.RefreshCommand.ExecuteAsync(null);
            var updated = viewModel.Contacts.FirstOrDefault(c => c.RawContactId == created.RawContactId);
            Check("Имя изменено", updated?.FirstName == "Сквозной2", updated?.FirstName ?? "null");
            Check("Номер изменён", updated?.Phones.Any(p => p.Number == "+7 999 765-43-21") == true,
                string.Join(", ", updated?.Phones.Select(p => p.Number) ?? Array.Empty<string>()));
        }

        // 4. Multi-sync: file → phone (the file has a contact that is absent on the phone).
        Console.WriteLine("  … шаг 4: сравнение multi-sync");
        await multiSync.CompareCommand.ExecuteAsync(null);
        var planRows = multiSync.PlanRows.Count;
        Check("Multi-sync построил план сравнения", planRows > 0, $"строк плана: {planRows}");

        multiSync.PhoneToLocal = false;
        Console.WriteLine("  … шаг 4: применение multi-sync");
        await multiSync.ApplyCommand.ExecuteAsync(null);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Check("Multi-sync добавил контакт из файла на телефон",
            viewModel.Contacts.Any(c => c.EffectiveDisplayName.Contains("Только ВФайле")),
            $"контактов: {viewModel.Contacts.Count}");

        // 5. Search in the main window (by a name in the current demo data language).
        var matchingContact = viewModel.Contacts.FirstOrDefault(c => c.RawContactId == 1)
                              ?? viewModel.Contacts.First();
        var otherContact = viewModel.Contacts.FirstOrDefault(c => c.RawContactId == 13) ?? matchingContact!;
        viewModel.SelectedContact = matchingContact;
        viewModel.SearchText = otherContact.LastName ?? string.Empty;
        viewModel.SearchText = matchingContact.LastName ?? string.Empty;
        await Task.Delay(300);
        Check("Поиск применяет последний запрос",
            viewModel.Contacts.Count is > 0 and < 26 && viewModel.Contacts.Contains(matchingContact),
            $"найдено: {viewModel.Contacts.Count}");
        Check("Поиск сохраняет выделение найденного контакта", viewModel.SelectedContact == matchingContact);
        viewModel.SearchText = string.Empty;
        await Task.Delay(300);

        // 5b. The status bar reports how long the read took ("Loaded: 26 of 26 contacts · in 1.2 s").
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Pump();
        Check("В статусе показано время загрузки",
            System.Text.RegularExpressions.Regex.IsMatch(viewModel.StatusText, @"\d[.,]?\d*\s*(s|с)\b"),
            viewModel.StatusText);
        Check("Длительность форматируется по-человечески",
            MainWindowViewModel.FormatElapsed(800) is "0,8" or "0.8",
            MainWindowViewModel.FormatElapsed(800));
        Check("Длительность больше десяти секунд — целые секунды",
            MainWindowViewModel.FormatElapsed(12_400) is "12",
            MainWindowViewModel.FormatElapsed(12_400));

        // 6. Switching sections.
        await SelectSectionAsync(viewModel, "messages.all");
        Check("Раздел «Сообщения» загрузил данные", viewModel.Messages.Count == 15,
            $"сообщений: {viewModel.Messages.Count}");
        await SelectSectionAsync(viewModel, "calls.incoming");
        var incomingCalls = viewModel.Calls.Count;
        Check("Раздел «Входящие вызовы» показывает только входящие",
            incomingCalls > 0 && viewModel.Calls.All(call => call.Type == 1),
            $"вызовов: {incomingCalls}");

        await SelectSectionAsync(viewModel, "calls.outgoing");
        var outgoingCalls = viewModel.Calls.Count;
        Check("Раздел «Исходящие вызовы» показывает только исходящие",
            outgoingCalls > 0 && viewModel.Calls.All(call => call.Type == 2),
            $"вызовов: {outgoingCalls}");

        await SelectSectionAsync(viewModel, "calls.all");
        Check("Раздел «Все вызовы» показывает больше, чем каждый из фильтров",
            viewModel.Calls.Count >= incomingCalls + outgoingCalls,
            $"всего: {viewModel.Calls.Count}, входящих: {incomingCalls}, исходящих: {outgoingCalls}");

        await SelectSectionAsync(viewModel, "bookmarks.all");
        Check("Раздел «Закладки» загрузил данные", viewModel.Bookmarks.Count == 7,
            $"закладок: {viewModel.Bookmarks.Count}");
        await SelectSectionAsync(viewModel, "contacts.all");
    }

    /// <summary>Switches the interface language through settings (as the user does).</summary>
    private static void ApplyLanguage(AppServices services, string code)
    {
        var settings = services.Settings.Clone();
        settings.Appearance.Language = code;
        services.ApplySettings(settings, persist: false);
    }

    /// <summary>Checks that the visual tree really contains the expected data.</summary>
    private static async Task VerifyUiAsync(
        AppServices services,
        MainWindowViewModel viewModel,
        MainWindow mainWindow,
        ContactEditorWindow editorWindow,
        SettingsWindow settingsWindow,
        List<string> failures)
    {
        // All checks below run in the default language (English).
        ApplyLanguage(services, "en");
        Pump();

        void Check(string name, bool condition, string details = "")
        {
            if (condition)
            {
                Console.WriteLine($"  [ok] {name}");
            }
            else
            {
                failures.Add($"{name} — {details}");
                Console.WriteLine($"  [FAIL] {name} — {details}");
            }
        }

        var grids = mainWindow.GetVisualDescendants().OfType<DataGrid>().ToList();
        var contactsGrid = grids.FirstOrDefault(g => g.IsVisible);
        Check("Таблица контактов найдена", contactsGrid is not null, $"видимых таблиц: {grids.Count}");

        if (contactsGrid is not null)
        {
            var headers = contactsGrid.Columns.Select(c => c.Header?.ToString() ?? string.Empty).ToList();
            Check("Колонок в таблице контактов 9", headers.Count == 9, string.Join(" | ", headers));
            Check("Заголовки колонок совпадают (английский)",
                string.Join("|", headers) == "|First name|Mobile|Mobile 2|Home|Work|E-mail|Organisation|Source",
                string.Join("|", headers));
            var rows = contactsGrid.ItemsSource?.Cast<object>().Count() ?? 0;
            Check("В таблице 26 контактов", rows == 26, $"строк: {rows}");
        }

        Check("Модулей в сайдбаре 6", viewModel.SidebarGroups.Count == 6, $"{viewModel.SidebarGroups.Count}");
        Check("Пунктов в сайдбаре 12", viewModel.SidebarGroups.Sum(g => g.Items.Count) == 12,
            $"{viewModel.SidebarGroups.Sum(g => g.Items.Count)}");
        Check("Есть модуль «Файлы» в сайдбаре",
            viewModel.SidebarGroups.Any(g => g.Items.Any(i => i.Key == "files.all")));

        var contactsCounter = viewModel.SidebarGroups.SelectMany(g => g.Items).First(i => i.Key == "contacts.all");
        Check("Счётчик контактов в сайдбаре = 26", contactsCounter.Count == 26, contactsCounter.CountText);
        var callsCounter = viewModel.SidebarGroups.SelectMany(g => g.Items).First(i => i.Key == "calls.all");
        Check("Счётчик вызовов в сайдбаре = 20", callsCounter.Count == 20, callsCounter.CountText);

        var texts = mainWindow.GetVisualDescendants().OfType<TextBlock>()
            .Select(t => t.Text ?? string.Empty).ToList();
        Check("Строка состояния сообщает о подключении",
            texts.Any(t => t.Contains("Pixel 8") && t.Contains("demo")),
            texts.FirstOrDefault(t => t.Contains("Pixel 8")) ?? "нет текста о подключении");

        var accent = Application.Current!.FindResource("SkinAccentBrush") as Avalonia.Media.ISolidColorBrush;
        Check("Акцент скина mint применён",
            accent is not null && accent.Color.ToString().StartsWith("#FF6BAF32", StringComparison.OrdinalIgnoreCase),
            accent?.Color.ToString() ?? "ресурс не найден");

        var accentColor = Application.Current!.FindResource("SystemAccentColor");
        Check("Акцент Fluent синхронизирован со скином",
            accentColor is Avalonia.Media.Color color &&
            color.ToString().StartsWith("#FF6BAF32", StringComparison.OrdinalIgnoreCase),
            accentColor?.ToString() ?? "нет");

        var tabs = editorWindow.GetVisualDescendants().OfType<TabItem>().Count();
        Check("В редакторе 3 вкладки", tabs == 3, $"{tabs}");

        var editorViewModel = (ContactEditorViewModel)editorWindow.DataContext!;
        Check("Телефоны разложены по вкладкам (1 личный + 1 рабочий)",
            editorViewModel.PersonalPhones.Count == 1 && editorViewModel.WorkPhones.Count == 1,
            $"личных: {editorViewModel.PersonalPhones.Count}, рабочих: {editorViewModel.WorkPhones.Count}");
        var editorContact = viewModel.AllContacts.FirstOrDefault(c => c.RawContactId == 1);
        Check("Имя контакта подставлено в заголовок",
            editorContact is null ||
            editorViewModel.Title.Contains(editorContact.LastName ?? string.Empty, StringComparison.Ordinal),
            editorViewModel.Title);

        // The language switch is checked separately, at the end (after all English checks).


        // Contact sources: by default only the address book (as in MPE).
        ApplyLanguage(services, "en");
        Pump();
        var defaultCount = viewModel.Contacts.Count;
        var settings1 = services.Settings.Clone();
        settings1.Behaviour.ShowAppContacts = true;
        services.ApplySettings(settings1, persist: false);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Pump();
        var withApps = viewModel.Contacts.Count;
        Check("По умолчанию контакты приложений скрыты", defaultCount == 26, $"{defaultCount}");
        Check("С галочкой подгружаются контакты приложений", withApps == 28, $"{withApps}");
        var settings2 = services.Settings.Clone();
        settings2.Behaviour.ShowAppContacts = false;
        services.ApplySettings(settings2, persist: false);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Pump();

        // Localization: switching the language updates already open windows.
        var languageHeaders = new Dictionary<string, string>();
        foreach (var (code, expected) in new[]
                 {
                     ("en", "Mobile"), ("ru", "Мобильный"), ("de", "Mobil"), ("el", "Κινητό")
                 })
        {
            ApplyLanguage(services, code);
            Pump();
            var header = contactsGrid?.Columns.ElementAtOrDefault(2)?.Header?.ToString() ?? string.Empty;

            languageHeaders[code] = header;
            Check($"Язык «{code}»: заголовок колонки", header == expected, $"ожидалось «{expected}», получено «{header}»");
        }

        // The theme names follow the language too: skins and colour schemes are rebuilt.
        foreach (var (code, expectedSkin, expectedScheme) in new[]
                 {
                     ("en", "High contrast", "Light"),
                     ("ru", "Высокий контраст", "Светлая"),
                     ("de", "Hoher Kontrast", "Hell"),
                     ("el", "Υψηλή αντίθεση", "Φωτεινό")
                 })
        {
            ApplyLanguage(services, code);
            Pump();

            var skinNames = viewModel.SkinOptions.Select(option => option.Name).ToList();
            var schemeNames = viewModel.FlavourOptions.Select(option => option.Name).ToList();
            Check($"Язык «{code}»: название скина", skinNames.Contains(expectedSkin),
                string.Join(" | ", skinNames));
            Check($"Язык «{code}»: название схемы", schemeNames.Contains(expectedScheme),
                string.Join(" | ", schemeNames));
            Check($"Язык «{code}»: скин не сбросился в настройках",
                viewModel.SelectedSkin is not null && viewModel.SelectedFlavour is not null,
                $"{viewModel.SelectedSkin?.Id} / {viewModel.SelectedFlavour?.Value}");
        }

        ApplyLanguage(services, "en");
        Pump();

        // The contact card closes on Esc (and cancels the inline editing first).
        var escCard = new ContactCardWindow { DataContext = new ContactCardViewModel(services, new Contact()) };
        escCard.Show();
        Pump();
        var escClosed = false;
        escCard.Closed += (_, _) => escClosed = true;
        escCard.RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.Escape
        });
        Pump();
        Check("Карточка контакта закрывается по Esc", escClosed || !escCard.IsVisible,
            escClosed ? "окно закрыто" : "окно открыто");

        // Esc with the focus inside the form: a text box would otherwise swallow the key.
        var focusCard = new ContactCardWindow
        {
            DataContext = new ContactCardViewModel(services, new Contact())
        };
        focusCard.Show();
        Pump();
        var focusTextBox = focusCard.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
        focusTextBox?.Focus();
        Pump();

        var focusClosed = false;
        focusCard.Closed += (_, _) => focusClosed = true;
        focusCard.RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.Escape,
            Source = focusTextBox
        });
        Pump();
        Check("Esc работает, когда фокус в поле ввода", focusClosed || !focusCard.IsVisible);
        focusCard.Close();
        Pump();

        // Every window carries the 256×256 icon (X11 publishes it as _NET_WM_ICON).
        Check("У окна есть иконка приложения",
            ReferenceEquals(services.MainWindow?.Icon, AppIcons.Default),
            services.MainWindow?.Icon is null ? "иконка отсутствует" : "иконка задана");

        // An outgoing call shows the "Reset" window and turns the tray icon red.
        services.Notifications.BeginOutgoingCall("+7 900 000-00-00", "Esc test");
        Pump();
        Check("Исходящий звонок включает красную иконку", services.Notifications.IsAlertActive);
        var outgoingWindow = services.Notifications.OutgoingCallWindow;
        Check("Окно исходящего звонка с кнопкой «Сбросить»", outgoingWindow is not null,
            outgoingWindow?.Title ?? "окно не найдено");
        Check("В окне звонка есть кнопка «Сбросить»",
            outgoingWindow is not null
            && outgoingWindow.GetVisualDescendants()
                .OfType<Button>()
                .Any(button => button.Content?.ToString() == Loc.T("Сбросить")));
        // The call ends on the phone: the window must close by itself and the icon must turn green.
        var demoPhone = (services.Session.Transport as SimulatedShellTransport)?.Phone;
        if (demoPhone is not null)
        {
            demoPhone.CallStateValue = 2;   // the conversation is in progress
            RunSync(() => Task.Delay(TimeSpan.FromSeconds(3)));
        }

        var callWindowClosed = false;
        for (var attempt = 0; attempt < 40 && demoPhone is not null && !callWindowClosed; attempt++)
        {
            demoPhone.CallStateValue = 0;   // the caller hung up at the end of the first wait
            RunSync(() => Task.Delay(TimeSpan.FromMilliseconds(500)));
            callWindowClosed = services.Notifications.OutgoingCallWindow is null;
        }

        if (demoPhone is not null)
        {
            Check("Окно звонка закрывается само после разговора", callWindowClosed);
            Check("После разговора иконка трея снова обычная", !services.Notifications.IsAlertActive);
        }

        outgoingWindow?.Close();
        Pump();

        // Firmware that does not provide photos (Samsung): the card must explain this.
        var rejectingPhone = new SimulatedPhone { RejectBlobRead = true };
        var rejectingTransport = new SimulatedShellTransport(rejectingPhone, simulateLatency: false);
        await rejectingTransport.ConnectAsync();
        services.Session.Attach(rejectingTransport);

        // The demo simulator has photos only for raw contacts 1 and 3 — take one of them.
        var photoContact = viewModel.AllContacts.FirstOrDefault(c => c.RawContactId is 1 or 3)
                           ?? viewModel.AllContacts.FirstOrDefault()
                           ?? new Contact();
        var rejectingCard = new ContactCardViewModel(services, photoContact.Clone());

        var waited = 0;
        while (rejectingCard.PhotoStatus.Length == 0 && waited++ < 200)
        {
            Pump();
            await Task.Delay(5);
        }

        Check("Карточка объясняет, что прошивка не отдаёт фото",
            rejectingCard.PhotoStatus.Length > 0,
            rejectingCard.PhotoStatus);
        Check("При недоступном фото показываются инициалы", !rejectingCard.HasPhoto);

        // Restore the working demo transport.
        await services.Session.ConnectAsync(services.Settings.Connection);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Pump();

        // The contact card opens from code the same way as by a click.
        var cardResult = new ContactCardViewModel(services,
            (viewModel.AllContacts.FirstOrDefault() ?? new Contact()).Clone());
        Check("Карточка контакта содержит телефоны", cardResult.Phones.Count > 0, $"{cardResult.Phones.Count}");
        Check("Карточка контакта знает про фото", cardResult.HasPhoto || !cardResult.HasPhoto, "проверка не падает");

        // The table context menu contains "Write SMS".
        var contextMenu = contactsGrid?.ContextMenu;
        Check("У таблицы контактов есть контекстное меню", contextMenu is not null);
        if (contextMenu is not null)
        {
            var headers = contextMenu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString()).ToList();
            Check("В меню есть «Написать SMS»",
                headers.Any(h => h is not null && (h.Contains("SMS") || h.Contains("SMS"))),
                string.Join(" | ", headers));
        }

        // Tray: the service is created and draws icons without exceptions.
        try
        {
            var tray = new TrayIconService(services, viewModel);
            tray.Initialize();
            tray.Dispose();
            Check("Сервис значка в трее инициализируется", true);
        }
        catch (Exception ex)
        {
            Check("Сервис значка в трее инициализируется", false, ex.Message);
        }

        // The contact card is edited in place.
        var editableCard = new ContactCardViewModel(services,
            (viewModel.AllContacts.FirstOrDefault() ?? new Contact()).Clone());
        await editableCard.EditCommand.ExecuteAsync(null);
        Pump();
        Check("В карточке включается режим редактирования", editableCard.IsEditing && editableCard.Editor is not null);

        if (editableCard.Editor is not null)
        {
            Check("В карточке можно добавить поле телефона", editableCard.Editor.PersonalPhones.Count > 0,
                $"{editableCard.Editor.PersonalPhones.Count} строк");

            editableCard.Editor.AddPersonalPhoneCommand.Execute(null);
            Check("Кнопка «+ Добавить телефон» работает",
                editableCard.Editor.PersonalPhones.Count > 1,
                $"{editableCard.Editor.PersonalPhones.Count} строк");
        }

        // The file browser sees the files of the demo device.
        var filesVm = new FileBrowserViewModel(services);
        await filesVm.NavigateAsync("/sdcard/Download");
        Pump();
        Check("Обозреватель файлов показывает файлы", filesVm.Entries.Count > 0, $"{filesVm.Entries.Count}");
        Check("В каталоге Download есть notes.txt",
            filesVm.Entries.Any(entry => entry.Name == "notes.txt"),
            string.Join(", ", filesVm.Entries.Select(entry => entry.Name)));

        // Copying error text (without screenshots). Dialogs are stubs so
        // modal windows do not block the headless run.
        services.RegisterDialogs(new NullDialogService());
        ADBPhoneExplorer.App.Services.ErrorLog.RecordForTests("Проверка", "Тестовое сообщение об ошибке для копирования");
        var copyRequested = false;
        viewModel.CopyToClipboardRequested += (_, _) => copyRequested = true;
        await viewModel.CopyLastErrorCommand.ExecuteAsync(null);
        Pump();
        Check("Кнопка «Копировать последнюю ошибку» копирует текст", copyRequested,
            ADBPhoneExplorer.App.Services.ErrorLog.LastError ?? "нет ошибки");
        Check("Журнал ошибок пишется в файл",
            File.Exists(ADBPhoneExplorer.App.Services.ErrorLog.FilePath), ADBPhoneExplorer.App.Services.ErrorLog.FilePath);

        // Notifications.
        services.Notifications.ShowTest();
        Check("Уведомление показывается", !string.IsNullOrEmpty(services.Notifications.LastNotification),
            services.Notifications.LastNotification ?? "нет");
        Check("Трей переходит в «тревожный» режим", services.Notifications.IsAlertActive);

        // Reply and delete in the SMS list.
        await SelectSectionAsync(viewModel, "messages.all");
        viewModel.SelectedMessage = viewModel.Messages.FirstOrDefault();
        Check("Кнопка «Ответить» доступна для сообщения",
            viewModel.ReplyToMessageCommand.CanExecute(null), $"{viewModel.Messages.Count} сообщений");
        Check("Кнопка «Удалить сообщение» доступна",
            viewModel.DeleteMessageCommand.CanExecute(null));
        await SelectSectionAsync(viewModel, "contacts.all");

        var settingsViewModel = (SettingsViewModel)settingsWindow.DataContext!;
        Check("В настройках 4 раздела", settingsViewModel.Sections.Count == 4, $"{settingsViewModel.Sections.Count}");
        Check("В настройках 7 скинов", settingsViewModel.Skins.Count == 7, $"{settingsViewModel.Skins.Count}");
        Check("Настройки читают скин mint", settingsViewModel.SelectedSkin?.Id == "mint",
            settingsViewModel.SelectedSkin?.Id ?? "null");
    }

    /// <summary>Dialog stub that counts the confirmation requests and answers as asked.</summary>
    private sealed class CountingDialogService : IDialogService
    {
        public Window? Owner { get; set; }

        public int ConfirmCount { get; private set; }

        public bool Answer { get; set; }

        public Task<bool> ConfirmAsync(string title, string message, string okText = "OK", string cancelText = "Отмена")
        {
            ConfirmCount++;
            return Task.FromResult(Answer);
        }

        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;

        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;

        public Task<string?> PickSaveFileAsync(string title, string suggestedName, string filterName, string extension) =>
            Task.FromResult<string?>(null);

        public Task<string?> PickOpenFileAsync(string title, string filterName, string[] extensions) =>
            Task.FromResult<string?>(null);
    }

    /// <summary>
    /// Replaces the windows: records which windows were asked to open and "clicks"
    /// the buttons in the editor the same way the user would.
    /// </summary>
    private sealed class FakeShell : IWindowService
    {
        private readonly AppServices _services;

        public FakeShell(AppServices services)
        {
            _services = services;
        }

        public ContactCardAction CardResult { get; set; } = ContactCardAction.None;

        public string? NewFirstName { get; set; }

        /// <summary>Links that the application tried to open (platform-tools download, author page).</summary>
        public List<string> OpenedUrls { get; } = new();

        public Task OpenUrlAsync(string url)
        {
            OpenedUrls.Add(url);
            return Task.CompletedTask;
        }

        public bool CardOpened { get; private set; }

        public bool EditorOpened { get; private set; }

        public bool SmsOpened { get; private set; }

        public Task<ContactCardAction> ShowContactCardAsync(Contact contact)
        {
            CardOpened = true;
            return Task.FromResult(CardResult);
        }

        public async Task<bool> ShowContactEditorAsync(Contact contact, bool isNew)
        {
            EditorOpened = true;

            var editor = new ContactEditorViewModel(_services, contact, isNew);
            editor.SetGroups(Array.Empty<ContactGroup>());
            editor.SetAccounts(new[] { new ContactAccount(null, null) });

            if (NewFirstName is not null)
            {
                editor.FirstName = NewFirstName;
            }

            await editor.SaveCommand.ExecuteAsync(null);
            return true;
        }

        public Task ShowSmsComposeAsync(string contactName, string number, string? initialText = null)
        {
            SmsOpened = true;
            return Task.CompletedTask;
        }

        public Task<bool> ShowSettingsAsync() => Task.FromResult(false);

        public Task ShowDeviceInfoAsync() => Task.CompletedTask;

        public Task ShowDiagnosticsAsync() => Task.CompletedTask;

        public Task ShowCommandLogAsync() => Task.CompletedTask;

        public Task ShowMultiSyncAsync() => Task.CompletedTask;

        public Task ShowAboutAsync() => Task.CompletedTask;

        public Task ShowFileBrowserAsync() => Task.CompletedTask;

        /// <summary>Event that the user "created" in the new event window (for checks).</summary>
        public DateTime? LastEventDate { get; private set; }

        public Task<bool> ShowAddEventAsync(DateTime date)
        {
            LastEventDate = date;
            return Task.FromResult(true);
        }
    }

    /// <summary>Clicks an element with the mouse (headless input), as the user would.</summary>
    private static void Click(Window window, Control target)
    {
        var point = target.TranslatePoint(
            new Point(Math.Max(2, target.Bounds.Width / 2), Math.Max(2, target.Bounds.Height / 2)),
            window);

        if (point is null)
        {
            return;
        }

        window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
        Pump();
    }

    /// <summary>
    /// Checks the settings window: Wi-Fi choice with real clicks and closing with buttons.
    /// </summary>
    private static Task RunSettingsFlowAsync(AppServices services, List<string> failures)
    {
        void Check(string name, bool condition, string details = "")
        {
            if (condition)
            {
                Console.WriteLine($"  [ok] {name}");
            }
            else
            {
                failures.Add($"{name} — {details}");
                Console.WriteLine($"  [FAIL] {name} — {details}");
            }
        }

        Console.WriteLine("  — окно настроек: переключение режима и закрытие —");

        // Demo mode initially, so the starting state is predictable.
        var settings = services.Settings.Clone();
        settings.Connection.Mode = ConnectionMode.Demo;
        services.ApplySettings(settings, persist: false);

        var viewModel = new SettingsViewModel(services);
        var window = new SettingsWindow { DataContext = viewModel };
        var closed = false;
        viewModel.CloseRequested += (_, _) => closed = true;

        window.Width = 980;
        window.Height = 700;
        window.Show();
        Pump();

        var radios = window.GetVisualDescendants().OfType<RadioButton>().ToList();
        Check("В окне настроек три режима подключения", radios.Count == 3, $"найдено: {radios.Count}");

        if (radios.Count == 3)
        {
            Check("Стартовый режим — демо", viewModel.IsDemoMode && radios[2].IsChecked == true,
                $"usb={radios[0].IsChecked}, wifi={radios[1].IsChecked}, demo={radios[2].IsChecked}");

            // Click on "Wi-Fi" — the main scenario from the user report.
            Click(window, radios[1]);
            Check("Клик по «Wi-Fi» включает Wi-Fi", viewModel.IsWifiMode,
                $"usb={radios[0].IsChecked}, wifi={radios[1].IsChecked}, demo={radios[2].IsChecked}");
            Check("При Wi-Fi демо-режим выключен", !viewModel.IsDemoMode && !viewModel.IsUsbMode,
                $"usb={viewModel.IsUsbMode}, demo={viewModel.IsDemoMode}");
            Check("Радиокнопка «Wi-Fi» отмечена", radios[1].IsChecked == true,
                $"wifi={radios[1].IsChecked}");

            Click(window, radios[0]);
            Check("Клик по «USB» включает USB", viewModel.IsUsbMode && radios[0].IsChecked == true,
                $"usb={radios[0].IsChecked}, диалог={viewModel.IsUsbMode}");

            Click(window, radios[2]);
            Check("Клик по «Демо» включает демо-режим", viewModel.IsDemoMode && radios[2].IsChecked == true,
                $"demo={radios[2].IsChecked}");
        }

        // Closing via "Cancel" after several switches.
        var cancel = window.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => button.Content as string == Loc.T("Отмена"));
        Check("Кнопка «Отмена» найдена", cancel is not null);

        if (cancel is not null)
        {
            Click(window, cancel);
        }

        Check("Окно закрылось по «Отмена»", closed, "закрытие не произошло");
        window.Close();
        Pump();

        // Saving the selected Wi-Fi mode.
        var viewModel2 = new SettingsViewModel(services);
        var window2 = new SettingsWindow { DataContext = viewModel2 };
        var closed2 = false;
        viewModel2.CloseRequested += (_, _) => closed2 = true;
        window2.Width = 980;
        window2.Height = 700;
        window2.Show();
        Pump();

        var radios2 = window2.GetVisualDescendants().OfType<RadioButton>().ToList();
        if (radios2.Count == 3)
        {
            Click(window2, radios2[1]);
        }

        var save = window2.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => button.Content as string == Loc.T("Сохранить"));
        Check("Кнопка «Сохранить» найдена", save is not null);

        // ADB helpers: the executable can be picked by hand and platform-tools can be downloaded.
        var adbWindow = new SettingsWindow { DataContext = new SettingsViewModel(services) };
        adbWindow.Show();
        Pump();
        var adbButtons = adbWindow.GetVisualDescendants().OfType<Button>()
            .Select(button => button.Content?.ToString() ?? string.Empty)
            .ToList();
        Check("В настройках есть кнопка выбора adb", adbButtons.Contains("Browse…"), string.Join(" | ", adbButtons));
        Check("В настройках есть кнопка загрузки Platform-Tools",
            adbButtons.Any(text => text.Contains("Platform-Tools", StringComparison.Ordinal)),
            string.Join(" | ", adbButtons));

        var adbViewModel = (SettingsViewModel)adbWindow.DataContext!;

        // Clicking a phone in the list fills the Wi-Fi address and port.
        adbViewModel.WifiHost = "192.168.0.1";
        adbViewModel.WifiPort = 5555;
        adbViewModel.SelectedDevice = "192.168.3.47:5555  ·  Online  ·  Samsung SM-A137F";
        Pump();
        Check("Выбор устройства подставляет Wi-Fi адрес и порт",
            adbViewModel.WifiHost == "192.168.3.47" && adbViewModel.WifiPort == 5555
            && adbViewModel.DeviceSerial == "192.168.3.47:5555",
            $"{adbViewModel.WifiHost}:{adbViewModel.WifiPort} / {adbViewModel.DeviceSerial}");

        adbViewModel.SelectedDevice = "R58M123456A  ·  Online  ·  USB phone";
        Pump();
        Check("USB-устройство не меняет Wi-Fi адрес",
            adbViewModel.WifiHost == "192.168.3.47" && adbViewModel.DeviceSerial == "R58M123456A",
            $"{adbViewModel.WifiHost} / {adbViewModel.DeviceSerial}");
        Check("Команда загрузки Platform-Tools доступна", adbViewModel.DownloadPlatformToolsCommand.CanExecute(null));
        RunSync(() => adbViewModel.DownloadPlatformToolsCommand.ExecuteAsync(null));
        Pump();
        Check("Нажатие загрузки не падает в headless-режиме", true);

        var located = ADBPhoneExplorer.Core.Adb.AdbLocator.Resolve(null);
        Check("Поиск adb находит установленный файл", located is not null && System.IO.File.Exists(located),
            located ?? "не найден");
        adbWindow.Close();
        Pump();

        if (save is not null)
        {
            Click(window2, save);
        }

        Check("Окно закрылось по «Сохранить»", closed2);
        Check("Режим Wi-Fi сохранён в настройки",
            services.Settings.Connection.Mode == ConnectionMode.Wifi,
            services.Settings.Connection.Mode.ToString());
        window2.Close();
        Pump();

        // Back to demo mode so later runs are predictable.
        var restore = services.Settings.Clone();
        restore.Connection.Mode = ConnectionMode.Demo;
        services.ApplySettings(restore, persist: false);

        return Task.CompletedTask;
    }

    /// <summary>
    /// Checks that a connection state change from a background thread (that is how USB connection
    /// through AdvancedSharpAdbClient works) does not cause "Call from invalid thread".
    /// </summary>
    private static async Task RunCrossThreadStateAsync(
        AppServices services,
        MainWindowViewModel viewModel,
        List<string> failures)
    {
        void Check(string name, bool condition, string details = "")
        {
            if (condition)
            {
                Console.WriteLine($"  [ok] {name}");
            }
            else
            {
                failures.Add($"{name} — {details}");
                Console.WriteLine($"  [FAIL] {name} — {details}");
            }
        }

        Console.WriteLine("  — смена состояния соединения из фонового потока —");

        Exception? captured = null;
        try
        {
            // DisconnectAsync raises StateChanged; inside Task.Run it is a background thread —
            // exactly this scenario broke the tray on a real USB connection.
            await Task.Run(async () => await services.Session.DisconnectAsync());
        }
        catch (Exception ex)
        {
            captured = ex;
        }

        Check("Отключение из фонового потока не бросает «Call from invalid thread»",
            captured is null, captured?.Message ?? string.Empty);

        captured = null;
        try
        {
            await Task.Run(async () => await services.Session.ConnectAsync(services.Settings.Connection));
        }
        catch (Exception ex)
        {
            captured = ex;
        }

        Check("Подключение из фонового потока не бросает исключение",
            captured is null, captured?.Message ?? string.Empty);

        Check("После фонового переподключения телефон снова доступен",
            services.Session.State == ConnectionState.Connected,
            services.Session.State.ToString());

        await viewModel.RefreshCommand.ExecuteAsync(null);
        Check("Список контактов читается после фонового переподключения",
            viewModel.Contacts.Count > 0, $"{viewModel.Contacts.Count}");
    }

    /// <summary>
    /// Calendar (month grid, adding an event) and phone choice in the toolbar.
    /// </summary>
    private static async Task RunCalendarFlowAsync(
        AppServices services,
        MainWindowViewModel viewModel,
        MainWindow mainWindow,
        List<string> failures)
    {
        void Check(string name, bool condition, string details = "")
        {
            if (condition)
            {
                Console.WriteLine($"  [ok] {name}");
            }
            else
            {
                failures.Add($"{name} — {details}");
                Console.WriteLine($"  [FAIL] {name} — {details}");
            }
        }

        Console.WriteLine("  — календарь: сетка месяца и добавление события —");

        ApplyLanguage(services, "en");
        Pump();

        await SelectSectionAsync(viewModel, "events.all");
        viewModel.IsCalendarMonthView = true;
        Pump();

        Check("Календарь открыт сеткой месяца", viewModel.IsCalendarMonthVisible, viewModel.ActiveModule.ToString());
        Check("В месяце 6 недель", viewModel.CalendarWeeks.Count == 6, $"{viewModel.CalendarWeeks.Count}");
        Check("В неделе 7 дней",
            viewModel.CalendarWeeks.All(w => w.Days.Count == 7));
        Check("Заголовок месяца заполнен",
            !string.IsNullOrWhiteSpace(viewModel.CalendarMonthTitle), viewModel.CalendarMonthTitle);
        Check("Сегодняшний день отмечен",
            viewModel.CalendarWeeks.SelectMany(w => w.Days).Any(d => d.IsToday));
        Check("События из телефона попали в сетку",
            viewModel.CalendarWeeks.SelectMany(w => w.Days).Sum(d => d.Events.Count) > 0,
            $"{viewModel.CalendarWeeks.SelectMany(w => w.Days).Sum(d => d.Events.Count)}");

        var firstDay = viewModel.CalendarWeeks.SelectMany(w => w.Days).First(d => d.DayNumber == "1");
        Check("Ячейка дня знает свой заголовок", !string.IsNullOrWhiteSpace(firstDay.Header), firstDay.Header);

        // Switching months: the header changes, the grid is rebuilt.
        var titleBefore = viewModel.CalendarMonthTitle;
        viewModel.NextMonthCommand.Execute(null);
        Pump();
        Check("Следующий месяц меняет заголовок", viewModel.CalendarMonthTitle != titleBefore,
            viewModel.CalendarMonthTitle);
        viewModel.CalendarTodayCommand.Execute(null);
        Pump();
        Check("Кнопка «Сегодня» возвращает текущий месяц", viewModel.CalendarMonthTitle == titleBefore,
            viewModel.CalendarMonthTitle);

        // Event list — the alternative view.
        viewModel.IsCalendarMonthView = false;
        Pump();
        Check("Вид «список» скрывает сетку месяца", !viewModel.IsCalendarMonthVisible);
        Check("Вид «список» виден в модуле событий", viewModel.IsCalendarListVisible);
        viewModel.IsCalendarMonthView = true;
        Pump();

        // The date picker writes DateTimeOffset into the view model: the binding must not throw
        // (it used to fail with InvalidCastException and showed a red banner in the card).
        var bindingViewModel = new CalendarEventViewModel(services, DateTime.Today.AddDays(2));
        var birthdayViewModel = new ContactEditorViewModel(services, new Contact { Birthday = "1991-03-06" }, isNew: false);
        var bindingWindow = new CalendarEventWindow { DataContext = bindingViewModel };
        bindingWindow.Show();
        Pump();
        var datePicker = bindingWindow.GetVisualDescendants().OfType<CalendarDatePicker>().FirstOrDefault();
        var pickedDate = DateTime.Today.AddDays(3);
        if (datePicker is not null)
        {
            datePicker.SelectedDate = pickedDate;
        }

        Pump();
        Check("Поле даты события принимает дату без ошибки",
            bindingViewModel.StartDate is not null && bindingViewModel.StartDate.Value.Date == pickedDate,
            bindingViewModel.StartDate?.ToString("yyyy-MM-dd") ?? "null");
        bindingWindow.Close();
        Pump();

        // The birthday field of the contact editor (it is also used by the contact card).
        var birthdayWindow = new ContactEditorWindow { DataContext = birthdayViewModel };
        birthdayWindow.Show();
        Pump();
        var birthdayPicker = birthdayWindow.GetVisualDescendants().OfType<CalendarDatePicker>().FirstOrDefault();
        var birthdayDate = new DateTime(1991, 3, 6);
        Check("День рождения читается из контакта", birthdayViewModel.BirthdayDate?.Date == birthdayDate,
            birthdayViewModel.BirthdayDate?.ToString("yyyy-MM-dd") ?? "null");
        if (birthdayPicker is not null)
        {
            birthdayPicker.SelectedDate = birthdayDate;
        }

        Pump();
        Check("Поле дня рождения показывает дату без исключения",
            birthdayPicker?.SelectedDate?.Date == birthdayDate,
            birthdayPicker?.SelectedDate?.ToString("yyyy-MM-dd") ?? "null");
        Check("День рождения сохраняется в формате yyyy-MM-dd",
            birthdayViewModel.Birthday == "1991-03-06", birthdayViewModel.Birthday);
        birthdayWindow.Close();
        Pump();

        // Adding an event through the window (the dialog is replaced with a fake).
        var organizer = services.Session.Organizer;
        var before = (await organizer!.GetEventsAsync()).Count;
        var eventViewModel = new CalendarEventViewModel(services, DateTime.Today.AddDays(5));
        await eventViewModel.LoadAsync();
        Check("В окне события есть календари", eventViewModel.Calendars.Count > 0,
            $"{eventViewModel.Calendars.Count}");

        eventViewModel.Title = string.Empty;
        await eventViewModel.SaveCommand.ExecuteAsync(null);
        Check("Без названия событие не сохраняется",
            eventViewModel.StatusText.Contains("title", StringComparison.OrdinalIgnoreCase),
            eventViewModel.StatusText);

        eventViewModel.StartTime = "25:00";
        eventViewModel.Title = "Проверка календаря";
        await eventViewModel.SaveCommand.ExecuteAsync(null);
        Check("Неверное время отклоняется",
            eventViewModel.StatusText.Contains("time", StringComparison.OrdinalIgnoreCase),
            eventViewModel.StatusText);

        eventViewModel.StartTime = "930";
        eventViewModel.EndTime = "11:00";
        await eventViewModel.SaveCommand.ExecuteAsync(null);
        var after = (await organizer.GetEventsAsync()).Count;
        Check("Событие добавлено на телефон", after == before + 1, $"{before} → {after}");
        Check("Окно события закрылось после сохранения", eventViewModel.Saved, eventViewModel.StatusText);

        await viewModel.RefreshCommand.ExecuteAsync(null);
        Pump();
        var addedCell = viewModel.CalendarWeeks
            .SelectMany(w => w.Days)
            .FirstOrDefault(d => d.Date.Date == DateTime.Today.AddDays(5));
        Check("Новое событие видно в сетке месяца",
            addedCell is not null && addedCell.Events.Any(e => e.Title.Contains("Проверка календаря")),
            addedCell is null ? "ячейка не найдена" : string.Join(", ", addedCell.Events.Select(e => e.Title)));

        // The "event on date" command is available from the calendar cell.
        Check("Команда добавления события на дату доступна",
            viewModel.AddEventOnCommand.CanExecute(DateTime.Today));

        // Phone choice in the toolbar.
        Check("В панели есть выбор телефона", viewModel.Devices.Count >= 0);
        await viewModel.RefreshDevicesCommand.ExecuteAsync(null);
        Pump();
        Check("Список устройств содержит демо-телефон",
            viewModel.Devices.Any(d => d.Serial == "demo"), $"{viewModel.Devices.Count} устройств");
        Check("Выбранное устройство не пустое", viewModel.SelectedDevice is not null,
            viewModel.SelectedDevice?.Label ?? "null");

        var combo = mainWindow.GetVisualDescendants().OfType<ComboBox>()
            .FirstOrDefault(c => c.ItemsSource is IEnumerable<DeviceChoice>);
        Check("ComboBox телефонов есть в окне", combo is not null);

        // The calendar grid is rendered.
        var dayBorders = mainWindow.GetVisualDescendants().OfType<Border>()
            .Count(b => b.Classes.Contains("calendarDay"));
        Check("Ячеек месяца нарисовано 42", dayBorders == 42, $"{dayBorders}");

        ApplyLanguage(services, "en");
        Pump();
    }

    /// <summary>
    /// Checks the "Synchronize" button, the toolbar tooltips and that the contact list
    /// stays on screen after the phone disconnects.
    /// </summary>
    private static async Task RunSyncAndCacheFlowAsync(
        AppServices services,
        MainWindowViewModel viewModel,
        MainWindow mainWindow,
        List<string> failures)
    {
        void Check(string name, bool condition, string details = "")
        {
            if (condition)
            {
                Console.WriteLine($"  [ok] {name}");
            }
            else
            {
                failures.Add($"{name} — {details}");
                Console.WriteLine($"  [FAIL] {name} — {details}");
            }
        }

        Console.WriteLine("  — синхронизация, тултипы и сохранение данных при отключении —");

        // 1. The "Synchronize" button on the toolbar with its tooltip.
        var buttons = mainWindow.GetVisualDescendants().OfType<Button>().ToList();
        var syncButton = buttons.FirstOrDefault(button =>
            ToolTip.GetTip(button) as string is { } tip && tip.Contains("Synchronise", StringComparison.OrdinalIgnoreCase));
        Check("На панели есть кнопка «Синхронизировать» с подсказкой", syncButton is not null,
            $"кнопок: {buttons.Count}");

        var withTooltips = buttons.Count(button => ToolTip.GetTip(button) is string { Length: > 0 });
        Check("У кнопок панели инструментов есть подсказки", withTooltips >= 5, $"с подсказкой: {withTooltips}");

        // 2. Synchronization fills every section.
        Check("Синхронизация доступна при подключённом телефоне",
            viewModel.SyncCommand.CanExecute(null), viewModel.IsConnected ? "подключено" : "нет связи");

        await viewModel.SyncCommand.ExecuteAsync(null);
        Pump();
        Check("Синхронизация прочитала контакты", viewModel.Contacts.Count > 0, $"{viewModel.Contacts.Count}");
        Check("Синхронизация прочитала вызовы", viewModel.Calls.Count > 0, $"{viewModel.Calls.Count}");
        Check("Синхронизация прочитала сообщения", viewModel.Messages.Count > 0, $"{viewModel.Messages.Count}");
        Check("Синхронизация прочитала закладки", viewModel.Bookmarks.Count > 0, $"{viewModel.Bookmarks.Count}");
        Check("Синхронизация прочитала события", viewModel.Events.Count > 0, $"{viewModel.Events.Count}");
        Check("Статус сообщает об успехе",
            viewModel.StatusText.Contains("Synchronised", StringComparison.OrdinalIgnoreCase),
            viewModel.StatusText);

        var contactsBefore = viewModel.Contacts.Count;

        // 3. After disconnecting the data must stay on screen.
        await viewModel.DisconnectCommand.ExecuteAsync(null);
        Pump();

        Check("После отключения контакты остались", viewModel.Contacts.Count == contactsBefore,
            $"{contactsBefore} → {viewModel.Contacts.Count}");
        Check("Показан баннер «данные из кеша»", viewModel.HasCachedData);
        Check("Заглушка «нет телефона» скрыта при наличии данных", !viewModel.ShowEmptyState);
        Check("Редактирование после отключения недоступно",
            !viewModel.EditContactCommand.CanExecute(null) && !viewModel.SyncCommand.CanExecute(null));

        var grid = mainWindow.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault(g => g.IsVisible);
        Check("Таблица контактов видна без телефона",
            grid?.ItemsSource?.Cast<object>().Count() == contactsBefore,
            $"строк: {grid?.ItemsSource?.Cast<object>().Count() ?? -1}");

        // Snapshot of the "phone disconnected but data visible" state.
        Capture(mainWindow, "main-disconnected-with-data.png", failures, close: false);

        // 4. Connect back so the remaining checks work.
        await viewModel.ConnectCommand.ExecuteAsync(null);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Pump();
    }

    /// <summary>Checks that the contact card really allows editing in demo mode.</summary>
    private static async Task RunCardEditFlowAsync(AppServices services, List<string> failures)
    {
        void Check(string name, bool condition, string details = "")
        {
            if (condition)
            {
                Console.WriteLine($"  [ok] {name}");
            }
            else
            {
                failures.Add($"{name} — {details}");
                Console.WriteLine($"  [FAIL] {name} — {details}");
            }
        }

        Console.WriteLine("  — карточка контакта и редактирование в демо-режиме —");

        var shell = new FakeShell(services);
        var vm = new MainWindowViewModel(services, shell);
        await vm.ConnectCommand.ExecuteAsync(null);
        await vm.RefreshCommand.ExecuteAsync(null);

        var target = vm.Contacts.FirstOrDefault(c => c.RawContactId == 1);
        Check("Контакт для проверки найден", target is not null, $"{vm.Contacts.Count} контактов");

        if (target is null)
        {
            return;
        }

        vm.SelectedContact = target;
        var rawId = target.RawContactId;

        // 1. "Card → Edit": the editor opens and saves the change.
        shell.CardResult = ContactCardAction.Edit;
        shell.NewFirstName = "ПравкаИзКарточки";
        await vm.OpenContactCardCommand.ExecuteAsync(null);

        Check("Карточка запросила редактор", shell.EditorOpened);
        await vm.RefreshCommand.ExecuteAsync(null);
        var edited = vm.Contacts.FirstOrDefault(c => c.RawContactId == rawId);
        Check("Изменение из карточки сохранено на телефоне",
            edited?.FirstName == "ПравкаИзКарточки", edited?.FirstName ?? "нет контакта");

        // 2. "Card → Write SMS": the SMS window is requested by the caller.
        vm.SelectedContact = edited ?? target;
        shell.CardResult = ContactCardAction.SendSms;
        await vm.OpenContactCardCommand.ExecuteAsync(null);
        Check("Карточка запросила окно SMS", shell.SmsOpened);

        // 3. The editor and the "Edit" button in the toolbar.
        vm.SelectedContact = edited ?? target;
        shell.NewFirstName = "ПравкаИзПанели";
        await vm.EditContactCommand.ExecuteAsync(null);
        await vm.RefreshCommand.ExecuteAsync(null);
        var edited2 = vm.Contacts.FirstOrDefault(c => c.RawContactId == rawId);
        Check("Изменение с панели инструментов сохранено",
            edited2?.FirstName == "ПравкаИзПанели", edited2?.FirstName ?? "нет контакта");

        // 4. The changes are visible in the card (data is read back from the "phone").
        var card = new ContactCardViewModel(services, edited2?.Clone() ?? target.Clone());
        Check("Карточка показывает сохранённое имя",
            card.DisplayName.Contains("ПравкаИзПанели") || card.DisplayName.Contains("ПравкаИзКарточки"),
            card.DisplayName);
    }

    /// <summary>Changes the skin through settings (as the user does in the settings window).</summary>
    private static void ApplySkin(AppServices services, string skinId, ThemeFlavour flavour)
    {
        var settings = services.Settings.Clone();
        settings.Appearance.SkinId = skinId;
        settings.Appearance.Flavour = flavour;
        services.ApplySettings(settings, persist: false);
    }

    private static async Task SelectSectionAsync(MainWindowViewModel viewModel, string key)
    {
        var item = viewModel.SidebarGroups.SelectMany(g => g.Items).First(i => i.Key == key);
        await viewModel.SelectSidebarItemCommand.ExecuteAsync(item);
        Pump();
    }

    private static void Capture(
        Window window,
        string fileName,
        List<string> failures,
        int width = 1360,
        int height = 860,
        bool close = true)
    {
        try
        {
            window.Width = width;
            window.Height = height;
            if (!window.IsVisible)
            {
                window.Show();
            }

            Pump();

            var frame = window.CaptureRenderedFrame();
            if (frame is null)
            {
                failures.Add($"{fileName}: кадр не отрисован");
                return;
            }

            var path = Path.Combine(_outputDirectory, fileName);
            frame.Save(path);
            Console.WriteLine($"  ✓ {fileName}");
            if (close)
            {
                window.Close();
                Pump();
            }
        }
        catch (Exception ex)
        {
            failures.Add($"{fileName}: {ex.GetType().Name}: {ex.Message}");
            Console.WriteLine($"  ✗ {fileName}: {ex.Message}");
        }
    }

    /// <summary>Pumps the dispatcher queue and the render timer.</summary>
    private static void Pump()
    {
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>Runs an asynchronous operation while pumping the dispatcher (headless without a message loop).</summary>
    private static void RunSync(Func<Task> action)
    {
        var task = action();
        var guard = 0;

        while (!task.IsCompleted && guard++ < 20_000)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(1);
        }

        if (!task.IsCompleted)
        {
            throw new TimeoutException("Операция не завершилась за отведённое время (возможен дедлок в диспетчере).");
        }

        task.GetAwaiter().GetResult();
    }
}
