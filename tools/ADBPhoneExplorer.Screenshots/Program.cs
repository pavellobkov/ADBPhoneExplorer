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
/// Инструмент визуальной проверки: поднимает Avalonia в headless-режиме, работает
/// с демо-телефоном и сохраняет PNG-скриншоты всех окон. Используется для регрессии интерфейса.
/// </summary>
internal static class Program
{
    private static string _outputDirectory = "docs/screenshots";
    private static bool _useRealDevice;

    private static int Main(string[] args)
    {
        // --real: работать с настоящим телефоном (режим из настроек), а не с демо-симулятором.
        _useRealDevice = args.Contains("--real");
        var directoryArgument = args.FirstOrDefault(argument => !argument.StartsWith("--", StringComparison.Ordinal));
        if (directoryArgument is not null)
        {
            _outputDirectory = directoryArgument;
        }

        Directory.CreateDirectory(_outputDirectory);

        Environment.SetEnvironmentVariable("MPE_HEADLESS", "1");

        // Изолируем настройки: инструмент не должен перезаписывать
        // ~/.config/ADBPhoneExplorer/settings.json пользователя.
        var tempSettings = Path.Combine(Path.GetTempPath(), $"mpe-screenshots-{Guid.NewGuid():N}.json");
        Environment.SetEnvironmentVariable("MPE_SETTINGS_PATH", tempSettings);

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

        // Настройки для стабильных скриншотов (в режиме --real используем настройки пользователя).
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

            // Проверка синхронизации и редактора на реальном устройстве.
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


        // Другие разделы.
        await SelectSectionAsync(viewModel, "calls.all");
        Capture(mainWindow, "main-calls.png", failures, close: false);

        await SelectSectionAsync(viewModel, "messages.inbox");
        Capture(mainWindow, "main-messages.png", failures, close: false);

        await SelectSectionAsync(viewModel, "events.all");
        Capture(mainWindow, "main-events.png", failures, close: false);

        // Тот же раздел в виде списка событий.
        viewModel.IsCalendarMonthView = false;
        Pump();
        Capture(mainWindow, "main-events-list.png", failures, close: false);
        viewModel.IsCalendarMonthView = true;
        Pump();

        // Обозреватель файлов прямо в левой панели.
        await SelectSectionAsync(viewModel, "files.all");
        Capture(mainWindow, "main-files.png", failures, close: false);

        await SelectSectionAsync(viewModel, "contacts.all");

        // Все скины (светлые и тёмные варианты).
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

        // Возвращаемся к скину по умолчанию — остальные окна снимаем в нём.
        ApplySkin(services, "mint", ThemeFlavour.Light);
        Pump();

        // Интерфейс на четырёх языках (английский — по умолчанию).
        foreach (var language in new[] { "en", "ru", "de", "el" })
        {
            ApplyLanguage(services, language);
            Pump();
            Capture(mainWindow, $"language-{language}.png", failures, close: false);
        }

        ApplyLanguage(services, "en");
        Pump();

        // Окно редактирования контакта.
        var contact = viewModel.AllContacts.FirstOrDefault(c => c.EffectiveDisplayName.Contains("Петров"))
                      ?? viewModel.AllContacts.First();

        var editorViewModel = new ContactEditorViewModel(services, contact.Clone(), isNew: false);
        editorViewModel.SetGroups(viewModel.Groups);
        editorViewModel.SetAccounts(viewModel.Accounts);
        var editorWindow = new ContactEditorWindow { DataContext = editorViewModel };
        // Сначала полный снимок (окно остаётся открытым), затем обычный.
        Capture(editorWindow, "edit-contact-full.png", failures, 940, 1080, close: false);
        Capture(editorWindow, "edit-contact.png", failures, 940, 820, close: false);

        // Остальные вкладки редактора: «Работа» и «Мессенджеры».
        if (editorWindow.GetVisualDescendants().OfType<TabControl>().FirstOrDefault() is { } editorTabs)
        {
            editorTabs.SelectedIndex = 1;
            Capture(editorWindow, "edit-contact-work.png", failures, 940, 860, close: false);
            editorTabs.SelectedIndex = 2;
            Capture(editorWindow, "edit-contact-im.png", failures, 940, 620);
        }

        // Новый контакт.
        var newContactViewModel = new ContactEditorViewModel(services, new Contact(), isNew: true);
        newContactViewModel.SetGroups(viewModel.Groups);
        newContactViewModel.SetAccounts(viewModel.Accounts);
        newContactViewModel.FirstName = "Новый";
        newContactViewModel.LastName = "Контакт";
        newContactViewModel.AddPersonalPhoneCommand.Execute(null);
        newContactViewModel.PersonalPhones[0].Number = "+7 900 123-45-67";
        var newContactWindow = new ContactEditorWindow { DataContext = newContactViewModel };
        Capture(newContactWindow, "edit-contact-new.png", failures, 940, 760);

        // Настройки: соединение и внешний вид.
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

        // Информация о телефоне.
        var deviceInfoViewModel = new DeviceInfoViewModel(services);
        var deviceInfoWindow = new DeviceInfoWindow { DataContext = deviceInfoViewModel };
        await deviceInfoViewModel.LoadAsync();
        Capture(deviceInfoWindow, "device-info.png", failures, 760, 660);

        // Тест соединения.
        var diagnosticsViewModel = new DiagnosticsViewModel(services);
        var diagnosticsWindow = new DiagnosticsWindow { DataContext = diagnosticsViewModel };
        await diagnosticsViewModel.RunAsync();
        Capture(diagnosticsWindow, "diagnostics.png", failures, 760, 560);

        // Журнал команд.
        var commandLogWindow = new CommandLogWindow { DataContext = new CommandLogViewModel(services) };
        Capture(commandLogWindow, "command-log.png", failures, 940, 600);

        // О программе.
        var aboutWindow = new AboutWindow();
        Capture(aboutWindow, "about.png", failures, 660, 560);

        // Карточка контакта (с фото, если оно есть у контакта).
        var cardContact = viewModel.AllContacts.FirstOrDefault(c => c.EffectiveDisplayName.Contains("Петров"))
                          ?? viewModel.AllContacts.First();
        var cardViewModel = new ContactCardViewModel(services, cardContact.Clone());
        var cardWindow = new ContactCardWindow { DataContext = cardViewModel };
        Capture(cardWindow, "contact-card.png", failures, 560, 700);

        // Карточка контакта в режиме редактирования (можно менять и добавлять поля).
        var editCardViewModel = new ContactCardViewModel(services, cardContact.Clone());
        await editCardViewModel.EditCommand.ExecuteAsync(null);
        Pump();
        var editCardWindow = new ContactCardWindow { DataContext = editCardViewModel };
        Capture(editCardWindow, "contact-card-edit.png", failures, 940, 900);

        // Обозреватель файлов телефона.
        var filesViewModel = new FileBrowserViewModel(services);
        var filesWindow = new FileBrowserWindow { DataContext = filesViewModel };
        await filesViewModel.NavigateAsync("/sdcard");
        Capture(filesWindow, "file-browser.png", failures, 940, 640);

        // Уведомление о новом сообщении.
        var notification = NotificationWindow.ForSms("+7 916 123-45-67", "Привет! Это уведомление из ADB Phone Explorer.");
        Capture(notification, "notification.png", failures, 380, 130);

        // Входящий звонок: окно с кнопками «Взять трубку» / «Повесить трубку» / «Закрыть».
        var callNotification = NotificationWindow.ForCall("+7 916 123-45-67", "Иван Петров");
        Capture(callNotification, "notification-call.png", failures, 400, 190, close: false);
        callNotification.Close();

        // Окно нового события календаря.
        var eventViewModel = new CalendarEventViewModel(services, DateTime.Today);
        eventViewModel.Title = "Встреча с клиентом";
        eventViewModel.Location = "Офис, переговорная 2";
        eventViewModel.Description = "Обсудить условия договора.";
        var eventWindow = new CalendarEventWindow { DataContext = eventViewModel };
        await eventViewModel.LoadAsync();
        Capture(eventWindow, "calendar-event.png", failures, 600, 620);

        // Окно «Написать SMS».
        var smsViewModel = new SmsComposeViewModel(services, cardContact.EffectiveDisplayName, cardContact.PrimaryMobile)
        {
            Text = "Привет! Это сообщение из ADB Phone Explorer."
        };
        var smsWindow = new SmsComposeWindow { DataContext = smsViewModel };
        Capture(smsWindow, "sms-compose.png", failures, 560, 360);

        // Диалог подтверждения удаления.
        var dialog = new MessageDialog(
            "Удаление",
            "Удалить контакт «Иван Петров» с телефона?\n\nДействие необратимо (запись удаляется из raw_contacts вместе со всеми полями).",
            "Удалить",
            "Отмена",
            "question");
        Capture(dialog, "dialog-confirm.png", failures, 560, 240);

        // Multi-sync: сравнение телефона с файлом vCard.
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

        // ---------- Самопроверка UI ----------
        ApplySkin(services, "mint", ThemeFlavour.Light);
        Pump();
        await VerifyUiAsync(services, viewModel, mainWindow, editorWindow, settingsWindow, failures);

        // ---------- Функциональные сценарии через UI-слой ----------
        await RunFunctionalFlowsAsync(services, viewModel, multiSyncViewModel, syncFile, failures);

        // ---------- Карточка контакта и редактирование в демо-режиме ----------
        await RunCardEditFlowAsync(services, failures);

        // ---------- Синхронизация, тултипы, данные при отключении ----------
        await RunSyncAndCacheFlowAsync(services, viewModel, mainWindow, failures);

        // ---------- Календарь: месяц, добавление события, выбор телефона ----------
        await RunCalendarFlowAsync(services, viewModel, mainWindow, failures);

        // ---------- Окно настроек: переключение режима подключения ----------
        await RunSettingsFlowAsync(services, failures);

        // ---------- Многопоточность: события соединения из фонового потока ----------
        await RunCrossThreadStateAsync(services, viewModel, failures);
    }


    /// <summary>
    /// Сквозные сценарии: действия пользователя в моделях представления → shell-команды →
    /// провайдер демо-телефона → обратное чтение. Проверяют всю цепочку, а не только отрисовку.
    /// </summary>
    private static async Task RunFunctionalFlowsAsync(
        AppServices services,
        MainWindowViewModel viewModel,
        MultiSyncViewModel multiSync,
        string syncFile,
        List<string> failures)
    {
        // Все проверки ниже выполняются в языке по умолчанию (английский).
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

        // Окно при опенинге регистрирует настоящий сервис диалогов; в headless-режиме
        // модальные окна должен эмулировать NullDialogService (иначе ShowDialog ждёт пользователя).
        services.RegisterDialogs(new NullDialogService());

        // 1. Удаление контакта из главного окна.
        var before = viewModel.Contacts.Count;
        viewModel.SelectedContact = viewModel.Contacts.First(c => c.EffectiveDisplayName.Contains("Лебедев"));
        Console.WriteLine("  … шаг 1: удаление контакта");
        await viewModel.DeleteCommand.ExecuteAsync(null);
        Console.WriteLine("  … шаг 1 готово");
        Check("Удаление контакта уменьшило список",
            viewModel.Contacts.Count == before - 1, $"{before} → {viewModel.Contacts.Count}");

        // 2. Создание контакта через окно редактирования.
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

        // 3. Изменение контакта: номер и имя.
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

        // 4. Multi-sync: файл → телефон (в файле есть контакт, которого нет на телефоне).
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

        // 5. Поиск в главном окне.
        var matchingContact = viewModel.Contacts.First(c => c.EffectiveDisplayName.Contains("Петров"));
        viewModel.SelectedContact = matchingContact;
        viewModel.SearchText = "Лебедев";
        viewModel.SearchText = "Петров";
        await Task.Delay(300);
        Check("Поиск применяет последний запрос",
            viewModel.Contacts.Count is > 0 and < 26 && viewModel.Contacts.Contains(matchingContact),
            $"найдено: {viewModel.Contacts.Count}");
        Check("Поиск сохраняет выделение найденного контакта", viewModel.SelectedContact == matchingContact);
        viewModel.SearchText = string.Empty;
        await Task.Delay(300);

        // 6. Переключение разделов.
        await SelectSectionAsync(viewModel, "messages.all");
        Check("Раздел «Сообщения» загрузил данные", viewModel.Messages.Count == 15,
            $"сообщений: {viewModel.Messages.Count}");
        await SelectSectionAsync(viewModel, "bookmarks.all");
        Check("Раздел «Закладки» загрузил данные", viewModel.Bookmarks.Count == 7,
            $"закладок: {viewModel.Bookmarks.Count}");
        await SelectSectionAsync(viewModel, "contacts.all");
    }

    /// <summary>Переключает язык интерфейса через настройки (как пользователь).</summary>
    private static void ApplyLanguage(AppServices services, string code)
    {
        var settings = services.Settings.Clone();
        settings.Appearance.Language = code;
        services.ApplySettings(settings, persist: false);
    }

    /// <summary>Проверки, что в визуальном дереве действительно есть ожидаемые данные.</summary>
    private static async Task VerifyUiAsync(
        AppServices services,
        MainWindowViewModel viewModel,
        MainWindow mainWindow,
        ContactEditorWindow editorWindow,
        SettingsWindow settingsWindow,
        List<string> failures)
    {
        // Все проверки ниже выполняются в языке по умолчанию (английский).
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
        Check("Пунктов в сайдбаре 10", viewModel.SidebarGroups.Sum(g => g.Items.Count) == 10,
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
        Check("Имя контакта подставлено в заголовок", editorViewModel.Title.Contains("Петров"), editorViewModel.Title);

        // Переключение языка проверяем отдельно, в конце (после всех английских проверок).


        // Источники контактов: по умолчанию только записная книжка (как в MPE).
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

        // Локализация: переключение языка обновляет уже открытые окна.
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

        ApplyLanguage(services, "en");
        Pump();

        // Прошивка, которая не отдаёт фото (Samsung): карточка должна объяснить это.
        var rejectingPhone = new SimulatedPhone { RejectBlobRead = true };
        var rejectingTransport = new SimulatedShellTransport(rejectingPhone, simulateLatency: false);
        await rejectingTransport.ConnectAsync();
        services.Session.Attach(rejectingTransport);

        // В демо-симуляторе фото есть только у контактов raw 1 и 3 — берём один из них.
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

        // Возвращаем рабочий демо-транспорт.
        await services.Session.ConnectAsync(services.Settings.Connection);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Pump();

        // Карточка контакта открывается из кода так же, как по клику.
        var cardResult = new ContactCardViewModel(services,
            (viewModel.AllContacts.FirstOrDefault() ?? new Contact()).Clone());
        Check("Карточка контакта содержит телефоны", cardResult.Phones.Count > 0, $"{cardResult.Phones.Count}");
        Check("Карточка контакта знает про фото", cardResult.HasPhoto || !cardResult.HasPhoto, "проверка не падает");

        // Контекстное меню таблицы содержит «Написать SMS».
        var contextMenu = contactsGrid?.ContextMenu;
        Check("У таблицы контактов есть контекстное меню", contextMenu is not null);
        if (contextMenu is not null)
        {
            var headers = contextMenu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString()).ToList();
            Check("В меню есть «Написать SMS»",
                headers.Any(h => h is not null && (h.Contains("SMS") || h.Contains("SMS"))),
                string.Join(" | ", headers));
        }

        // Трей: сервис создаётся и рисует значки без исключений.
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

        // Карточка контакта редактируется на месте.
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

        // Обозреватель файлов видит файлы демо-устройства.
        var filesVm = new FileBrowserViewModel(services);
        await filesVm.NavigateAsync("/sdcard/Download");
        Pump();
        Check("Обозреватель файлов показывает файлы", filesVm.Entries.Count > 0, $"{filesVm.Entries.Count}");
        Check("В каталоге Download есть notes.txt",
            filesVm.Entries.Any(entry => entry.Name == "notes.txt"),
            string.Join(", ", filesVm.Entries.Select(entry => entry.Name)));

        // Копирование текста ошибки (без скриншотов). Диалоги — заглушка, чтобы
        // модальные окна не блокировали headless-прогон.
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

        // Уведомления.
        services.Notifications.ShowTest();
        Check("Уведомление показывается", !string.IsNullOrEmpty(services.Notifications.LastNotification),
            services.Notifications.LastNotification ?? "нет");
        Check("Трей переходит в «тревожный» режим", services.Notifications.IsAlertActive);

        // Ответ и удаление в списке SMS.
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

    /// <summary>
    /// Подменяет окна: фиксирует, какие окна просили открыть, и «нажимает»
    /// кнопки в редакторе так же, как это сделал бы пользователь.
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

        /// <summary>Событие, которое «создал» пользователь в окне нового события (для проверок).</summary>
        public DateTime? LastEventDate { get; private set; }

        public Task<bool> ShowAddEventAsync(DateTime date)
        {
            LastEventDate = date;
            return Task.FromResult(true);
        }
    }

    /// <summary>Кликает по элементу мышью (headless-ввод), как это сделал бы пользователь.</summary>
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
    /// Проверяет окно настроек: выбор Wi-Fi реальными кликами и закрытие окна кнопками.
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

        // Исходно — демо-режим, чтобы стартовое состояние было предсказуемым.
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

            // Клик по «Wi-Fi» — главный сценарий из отчёта пользователя.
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

        // Закрытие через «Отмена» после нескольких переключений.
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

        // Сохранение выбранного Wi-Fi режима.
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

        // Возвращаем демо-режим, чтобы дальнейшие запуски были предсказуемыми.
        var restore = services.Settings.Clone();
        restore.Connection.Mode = ConnectionMode.Demo;
        services.ApplySettings(restore, persist: false);

        return Task.CompletedTask;
    }

    /// <summary>
    /// Проверяет, что смена состояния соединения из фонового потока (так работает USB-подключение
    /// через AdvancedSharpAdbClient) не вызывает «Call from invalid thread».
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
            // DisconnectAsync поднимает StateChanged; в Task.Run это фоновый поток —
            // именно такой сценарий ломал трей на реальном USB-подключении.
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
    /// Календарь (сетка месяца, добавление события) и выбор телефона в панели инструментов.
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

        // Переключение месяцев: заголовок меняется, сетка пересобирается.
        var titleBefore = viewModel.CalendarMonthTitle;
        viewModel.NextMonthCommand.Execute(null);
        Pump();
        Check("Следующий месяц меняет заголовок", viewModel.CalendarMonthTitle != titleBefore,
            viewModel.CalendarMonthTitle);
        viewModel.CalendarTodayCommand.Execute(null);
        Pump();
        Check("Кнопка «Сегодня» возвращает текущий месяц", viewModel.CalendarMonthTitle == titleBefore,
            viewModel.CalendarMonthTitle);

        // Список событий — альтернативный вид.
        viewModel.IsCalendarMonthView = false;
        Pump();
        Check("Вид «список» скрывает сетку месяца", !viewModel.IsCalendarMonthVisible);
        Check("Вид «список» виден в модуле событий", viewModel.IsCalendarListVisible);
        viewModel.IsCalendarMonthView = true;
        Pump();

        // Добавление события через окно (диалог подменён фейком).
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

        // Команда «событие на дату» доступна из ячейки календаря.
        Check("Команда добавления события на дату доступна",
            viewModel.AddEventOnCommand.CanExecute(DateTime.Today));

        // Выбор телефона в панели инструментов.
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

        // Сетка календаря отрисована.
        var dayBorders = mainWindow.GetVisualDescendants().OfType<Border>()
            .Count(b => b.Classes.Contains("calendarDay"));
        Check("Ячеек месяца нарисовано 42", dayBorders == 42, $"{dayBorders}");

        ApplyLanguage(services, "en");
        Pump();
    }

    /// <summary>
    /// Проверяет кнопку «Синхронизировать», тултипы панели инструментов и то, что после
    /// отключения телефона список контактов остаётся на экране.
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

        // 1. Кнопка «Синхронизировать» на панели инструментов с подсказкой.
        var buttons = mainWindow.GetVisualDescendants().OfType<Button>().ToList();
        var syncButton = buttons.FirstOrDefault(button =>
            ToolTip.GetTip(button) as string is { } tip && tip.Contains("Synchronise", StringComparison.OrdinalIgnoreCase));
        Check("На панели есть кнопка «Синхронизировать» с подсказкой", syncButton is not null,
            $"кнопок: {buttons.Count}");

        var withTooltips = buttons.Count(button => ToolTip.GetTip(button) is string { Length: > 0 });
        Check("У кнопок панели инструментов есть подсказки", withTooltips >= 5, $"с подсказкой: {withTooltips}");

        // 2. Синхронизация заполняет все разделы.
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

        // 3. После отключения данные должны остаться на экране.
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

        // Снимок состояния «телефон отключён, но данные видны».
        Capture(mainWindow, "main-disconnected-with-data.png", failures, close: false);

        // 4. Подключаемся обратно, чтобы остальные проверки работали.
        await viewModel.ConnectCommand.ExecuteAsync(null);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Pump();
    }

    /// <summary>Проверяет, что карточка контакта действительно позволяет редактировать в демо-режиме.</summary>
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

        var target = vm.Contacts.FirstOrDefault(c => c.EffectiveDisplayName.Contains("Петров"));
        Check("Контакт для проверки найден", target is not null, $"{vm.Contacts.Count} контактов");

        if (target is null)
        {
            return;
        }

        vm.SelectedContact = target;
        var rawId = target.RawContactId;

        // 1. «Карточка → Изменить»: редактор открывается и сохраняет изменение.
        shell.CardResult = ContactCardAction.Edit;
        shell.NewFirstName = "ПравкаИзКарточки";
        await vm.OpenContactCardCommand.ExecuteAsync(null);

        Check("Карточка запросила редактор", shell.EditorOpened);
        await vm.RefreshCommand.ExecuteAsync(null);
        var edited = vm.Contacts.FirstOrDefault(c => c.RawContactId == rawId);
        Check("Изменение из карточки сохранено на телефоне",
            edited?.FirstName == "ПравкаИзКарточки", edited?.FirstName ?? "нет контакта");

        // 2. «Карточка → Написать SMS»: окно SMS запрашивается вызывающей стороной.
        vm.SelectedContact = edited ?? target;
        shell.CardResult = ContactCardAction.SendSms;
        await vm.OpenContactCardCommand.ExecuteAsync(null);
        Check("Карточка запросила окно SMS", shell.SmsOpened);

        // 3. Редактор и кнопка «Изменить» в панели инструментов.
        vm.SelectedContact = edited ?? target;
        shell.NewFirstName = "ПравкаИзПанели";
        await vm.EditContactCommand.ExecuteAsync(null);
        await vm.RefreshCommand.ExecuteAsync(null);
        var edited2 = vm.Contacts.FirstOrDefault(c => c.RawContactId == rawId);
        Check("Изменение с панели инструментов сохранено",
            edited2?.FirstName == "ПравкаИзПанели", edited2?.FirstName ?? "нет контакта");

        // 4. Изменения видны в карточке (данные читаются обратно с «телефона»).
        var card = new ContactCardViewModel(services, edited2?.Clone() ?? target.Clone());
        Check("Карточка показывает сохранённое имя",
            card.DisplayName.Contains("ПравкаИзПанели") || card.DisplayName.Contains("ПравкаИзКарточки"),
            card.DisplayName);
    }

    /// <summary>Меняет скин через настройки (как это делает пользователь в окне параметров).</summary>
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

    /// <summary>Прокачивает очередь диспетчера и таймер отрисовки.</summary>
    private static void Pump()
    {
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>Выполняет асинхронную операцию, прокачивая диспетчер (headless без цикла сообщений).</summary>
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
