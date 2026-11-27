using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.Core.ImportExport;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Services;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>Строка таблицы «свойство → значение».</summary>
public sealed record InfoRow(string Name, string Value);

/// <summary>Окно «Информация о телефоне».</summary>
public sealed partial class DeviceInfoViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public DeviceInfoViewModel(AppServices services)
    {
        _services = services;
    }

    public ObservableCollection<InfoRow> Rows { get; } = new();

    [ObservableProperty]
    private string _header = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [RelayCommand]
    public async Task LoadAsync()
    {
        var infoService = _services.Session.DeviceInfo;
        if (infoService is null || _services.Session.State != ConnectionState.Connected)
        {
            Rows.Clear();
            Header = Loc.T("Устройство не подключено");
            return;
        }

        IsBusy = true;
        try
        {
            var info = await infoService.GetDeviceInfoAsync().ConfigureAwait(true);
            Fill(info);
        }
        catch (Exception ex)
        {
            Header = Loc.T("Ошибка чтения: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Заполняет таблицу значениями (вынесено для тестов и инструмента скриншотов).</summary>
    public void Fill(DeviceInfo info)
    {
        Rows.Clear();
        Header = info.DisplayName ?? Loc.T("Устройство");

        void Add(string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                Rows.Add(new InfoRow(name, value!));
            }
        }

        Add(Loc.T("Модель"), info.DisplayName);
        Add(Loc.T("Производитель"), info.Manufacturer);
        Add(Loc.T("Кодовое имя"), info.ProductName);
        Add(Loc.T("Версия Android"), info.AndroidVersion);
        Add(Loc.T("Уровень API"), info.ApiLevel);
        Add(Loc.T("Сборка"), info.BuildId);
        Add(Loc.T("Архитектура"), info.CpuAbi);
        Add(Loc.T("Язык и регион"), info.Locale);
        Add(Loc.T("Серийный номер"), info.Serial);
        Add(Loc.T("Оператор SIM"), info.SimOperator);
        Add(Loc.T("Разрешение экрана"), info.ScreenResolution);
        Add(Loc.T("Заряд батареи"), info.BatteryLevel is null ? null : Loc.T("{0} %", info.BatteryLevel));
        Add(Loc.T("Состояние батареи"), info.BatteryStatus);
        Add(Loc.T("Температура батареи"), info.BatteryTemperature);
        Add(Loc.T("Всего памяти /data"), info.StorageTotal);
        Add(Loc.T("Свободно памяти /data"), info.StorageFree);
        Add(Loc.T("Отпечаток сборки"), info.BuildFingerprint);
        Add(Loc.T("Соединение"), _services.Session.Transport?.Kind switch
        {
            Core.Abstractions.ConnectionKind.Usb => "ADB · USB",
            Core.Abstractions.ConnectionKind.TcpIp => "ADB · Wi-Fi",
            Core.Abstractions.ConnectionKind.Demo => Loc.T("Демо-режим (симулятор)"),
            _ => null
        });
    }
}

/// <summary>Окно «Тест соединения».</summary>
public sealed partial class DiagnosticsViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public DiagnosticsViewModel(AppServices services)
    {
        _services = services;
    }

    public ObservableCollection<DiagnosticCheck> Checks { get; } = new();

    [ObservableProperty]
    private string _summary = Loc.T("Нажмите «Проверить», чтобы выполнить диагностику ADB.");

    [ObservableProperty]
    private bool _isBusy;

    [RelayCommand]
    public async Task RunAsync()
    {
        var service = _services.Session.DeviceInfo;
        if (service is null)
        {
            Checks.Clear();
            Summary = Loc.T("Устройство не подключено — диагностика невозможна.");
            return;
        }

        IsBusy = true;
        Checks.Clear();
        try
        {
            var checks = await service.RunDiagnosticsAsync().ConfigureAwait(true);
            foreach (var check in checks)
            {
                Checks.Add(check);
            }

            var passed = checks.Count(c => c.Passed);
            Summary = Loc.T("Пройдено {0} из {1} проверок.", passed, checks.Count);
        }
        catch (Exception ex)
        {
            Summary = Loc.T("Ошибка диагностики: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Заполнение из готового списка (для скриншотов).</summary>
    public void Fill(IEnumerable<DiagnosticCheck> checks)
    {
        Checks.Clear();
        foreach (var check in checks)
        {
            Checks.Add(check);
        }

        Summary = Loc.T("Пройдено {0} из {1} проверок.", Checks.Count(c => c.Passed), Checks.Count);
    }
}

/// <summary>Окно «Журнал команд» — показывает реальные shell-команды.</summary>
public sealed partial class CommandLogViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public CommandLogViewModel(AppServices services)
    {
        _services = services;
        Reload();
    }

    public ObservableCollection<string> Commands { get; } = new();

    [ObservableProperty]
    private string _hint = Loc.T("Каждая строка — команда, отправленная на телефон через adb shell.");

    [RelayCommand]
    private void Reload()
    {
        Commands.Clear();
        foreach (var command in _services.Session.CommandLog.AsEnumerable().Reverse().Take(300))
        {
            Commands.Add(command);
        }

        Hint = Commands.Count == 0
            ? Loc.T("Журнал пуст: выполните любое действие с данными телефона.")
            : Loc.T("Команд в журнале: {0} (новые сверху).", Commands.Count);
    }

    [RelayCommand]
    private void CopyAll()
    {
        // Копирование выполняет представление (нужен доступ к буферу обмена).
        CopyRequested?.Invoke(this, string.Join(Environment.NewLine, Commands));
    }

    public event EventHandler<string>? CopyRequested;
}

/// <summary>Действие в плане мультисинхронизации, подготовленное для отображения.</summary>
public sealed record SyncPlanRow(string Action, string Contact, string Details);

/// <summary>Окно «Multi-sync»: синхронизация телефон ↔ файл.</summary>
public sealed partial class MultiSyncViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private List<Contact> _local = new();
    private List<Contact> _phone = new();
    private SyncPlan? _plan;
    private string? _filePath;

    public MultiSyncViewModel(AppServices services)
    {
        _services = services;
    }

    public ObservableCollection<SyncPlanRow> PlanRows { get; } = new();

    [ObservableProperty]
    private string _filePathText = Loc.T("Файл не выбран");

    [ObservableProperty]
    private bool _phoneToLocal = true;

    [ObservableProperty]
    private bool _deleteMissing;

    [ObservableProperty]
    private string _summary = Loc.T("Выберите файл vCard/CSV и нажмите «Сравнить».");

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    public event EventHandler? CloseRequested;

    [RelayCommand]
    private async Task PickFileAsync()
    {
        var path = await _services.Dialogs
            .PickOpenFileAsync(Loc.T("Файл с контактами"), Loc.T("Контакты (vCard, CSV)"), new[] { "vcf", "vcard", "csv" })
            .ConfigureAwait(true);

        if (path is null)
        {
            return;
        }

        _filePath = path;
        FilePathText = path;
        await LoadLocalAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task CompareAsync()
    {
        ErrorMessage = string.Empty;

        if (_filePath is null)
        {
            ErrorMessage = Loc.T("Сначала выберите файл с контактами.");
            return;
        }

        var contactsService = _services.Session.Contacts;
        if (contactsService is null)
        {
            ErrorMessage = Loc.T("Нет соединения с телефоном.");
            return;
        }

        IsBusy = true;
        try
        {
            await LoadLocalAsync().ConfigureAwait(true);
            _phone = (await contactsService.GetContactsAsync().ConfigureAwait(true)).ToList();
            _plan = _services.SyncService.BuildPlan(_local, _phone, DeleteMissing);
            FillPlan(_plan);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        ErrorMessage = string.Empty;
        if (_plan is null || _plan.TotalActions == 0)
        {
            ErrorMessage = Loc.T("Нет изменений для применения. Сначала выполните сравнение.");
            return;
        }

        IsBusy = true;
        try
        {
            if (PhoneToLocal)
            {
                var merged = MergeForFile();
                var text = _filePath!.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
                    ? CsvContacts.Write(merged)
                    : VCardWriter.Write(merged);

                await File.WriteAllTextAsync(_filePath, text).ConfigureAwait(true);
                Summary = Loc.T("Файл обновлён: контактов {0}.", merged.Count);
            }
            else
            {
                var contactsService = _services.Session.Contacts!;
                var progress = new Progress<ProgressReport>(report => Summary = report.Message);
                await _services.SyncService
                    .ApplyPlanAsync(_plan, contactsService, SyncDirection.LocalToPhone, progress)
                    .ConfigureAwait(true);
                Summary = Loc.T("Изменения применены к телефону.");
            }

            await CompareAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Задаёт файл напрямую (используется инструментом скриншотов и тестами).</summary>
    public async Task SetFileAsync(string path)
    {
        _filePath = path;
        FilePathText = path;
        await LoadLocalAsync().ConfigureAwait(true);
    }

    // ---------------------------------------------------------------- SMS/календарь --

    [ObservableProperty]
    private string _smsStatus = string.Empty;

    [ObservableProperty]
    private string _calendarStatus = string.Empty;

    /// <summary>Экспорт всех SMS в JSON-файл.</summary>
    [RelayCommand]
    private async Task ExportSmsAsync()
    {
        var service = _services.Session.SmsBackup;
        if (service is null)
        {
            SmsStatus = Loc.T("Нет соединения с телефоном.");
            return;
        }

        var path = await _services.Dialogs
            .PickSaveFileAsync(Loc.T("Сохранить резервную копию SMS"),
                $"sms-{DateTime.Now:yyyy-MM-dd}.json", "JSON", "json")
            .ConfigureAwait(true);

        if (path is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var messages = await service.ReadAllAsync().ConfigureAwait(true);
            await File.WriteAllTextAsync(path, SmsBackupService.ExportJson(messages)).ConfigureAwait(true);
            SmsStatus = Loc.T("Экспортировано сообщений: {0} → {1}", messages.Count, Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            SmsStatus = Loc.T("Ошибка экспорта: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Импорт SMS из JSON-файла на телефон.</summary>
    [RelayCommand]
    private async Task ImportSmsAsync()
    {
        var service = _services.Session.SmsBackup;
        if (service is null)
        {
            SmsStatus = Loc.T("Нет соединения с телефоном.");
            return;
        }

        var path = await _services.Dialogs
            .PickOpenFileAsync(Loc.T("Выберите файл резервной копии SMS"), "JSON", new[] { "json" })
            .ConfigureAwait(true);

        if (path is null)
        {
            return;
        }

        var confirmed = await _services.Dialogs.ConfirmAsync(Loc.T("Импорт SMS"),
            Loc.T("Добавить все SMS из файла «{0}» на телефон?", Path.GetFileName(path)),
            Loc.T("Импортировать"), Loc.T("Отмена")).ConfigureAwait(true);

        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var text = await File.ReadAllTextAsync(path).ConfigureAwait(true);
            var messages = SmsBackupService.ImportJson(text);
            var progress = new Progress<ProgressReport>(report => SmsStatus = report.Message);
            var restored = await service.RestoreAsync(messages, progress).ConfigureAwait(true);
            SmsStatus = Loc.T("Импортировано сообщений: {0}", restored);
        }
        catch (Exception ex)
        {
            SmsStatus = Loc.T("Ошибка импорта: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Экспорт событий календаря в .ics.</summary>
    [RelayCommand]
    private async Task ExportCalendarAsync()
    {
        var service = _services.Session.CalendarBackup;
        if (service is null)
        {
            CalendarStatus = Loc.T("Нет соединения с телефоном.");
            return;
        }

        var path = await _services.Dialogs
            .PickSaveFileAsync(Loc.T("Сохранить резервную копию календаря"),
                $"calendar-{DateTime.Now:yyyy-MM-dd}.ics", "iCalendar", "ics")
            .ConfigureAwait(true);

        if (path is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var events = await service.ReadAllAsync().ConfigureAwait(true);
            await File.WriteAllTextAsync(path, CalendarBackupService.ExportICal(events)).ConfigureAwait(true);
            CalendarStatus = Loc.T("Экспортировано событий: {0} → {1}", events.Count, Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            CalendarStatus = Loc.T("Ошибка экспорта: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Импорт событий из .ics в календарь телефона.</summary>
    [RelayCommand]
    private async Task ImportCalendarAsync()
    {
        var service = _services.Session.CalendarBackup;
        if (service is null)
        {
            CalendarStatus = Loc.T("Нет соединения с телефоном.");
            return;
        }

        var path = await _services.Dialogs
            .PickOpenFileAsync(Loc.T("Выберите файл календаря (.ics)"), "iCalendar", new[] { "ics", "ical", "ifb" })
            .ConfigureAwait(true);

        if (path is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var calendarId = await service.ResolveWritableCalendarIdAsync().ConfigureAwait(true);
            if (calendarId is null)
            {
                CalendarStatus = Loc.T("На телефоне не найден календарь для записи.");
                return;
            }

            var text = await File.ReadAllTextAsync(path).ConfigureAwait(true);
            var events = CalendarBackupService.ImportICal(text);
            var progress = new Progress<ProgressReport>(report => CalendarStatus = report.Message);
            var restored = await service.RestoreAsync(events, calendarId.Value, progress).ConfigureAwait(true);
            CalendarStatus = Loc.T("Импортировано событий: {0}", restored);
        }
        catch (Exception ex)
        {
            CalendarStatus = Loc.T("Ошибка импорта: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

    private async Task LoadLocalAsync()
    {
        if (_filePath is null || !File.Exists(_filePath))
        {
            _local = new List<Contact>();
            return;
        }

        var text = await File.ReadAllTextAsync(_filePath).ConfigureAwait(true);
        _local = _filePath.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
            ? CsvContacts.Read(text)
            : VCardReader.Read(text);

        Summary = Loc.T("В файле контактов: {0}.", _local.Count);
    }

    private void FillPlan(SyncPlan plan)
    {
        PlanRows.Clear();

        foreach (var contact in plan.ToAddToPhone)
        {
            PlanRows.Add(new SyncPlanRow(Loc.T("Добавить на телефон"), contact.EffectiveDisplayName, Describe(contact)));
        }

        foreach (var (local, phone) in plan.ToUpdatePhone)
        {
            PlanRows.Add(new SyncPlanRow(Loc.T("Обновить на телефоне"), phone.EffectiveDisplayName, Describe(local)));
        }

        foreach (var contact in plan.ToAddToLocal)
        {
            PlanRows.Add(new SyncPlanRow(Loc.T("Добавить в файл"), contact.EffectiveDisplayName, Describe(contact)));
        }

        foreach (var contact in plan.ToDeleteOnPhone)
        {
            PlanRows.Add(new SyncPlanRow(Loc.T("Удалить на телефоне"), contact.EffectiveDisplayName, Describe(contact)));
        }

        Summary = plan.Describe();

        static string Describe(Contact contact)
        {
            var phone = contact.Phones.FirstOrDefault()?.Number ?? "—";
            var email = contact.Emails.FirstOrDefault()?.Address;
            return email is null ? phone : $"{phone} · {email}";
        }
    }

    private List<Contact> MergeForFile()
    {
        var result = _local.ToDictionary(ContactSyncService.PrimaryKey, c => c);

        foreach (var contact in _phone)
        {
            var key = ContactSyncService.PrimaryKey(contact);
            if (result.TryGetValue(key, out var existing))
            {
                result[key] = ContactSyncService.MergeIntoPhone(existing, contact);
            }
            else
            {
                result[key] = contact.Clone();
            }
        }

        return result.Values.ToList();
    }
}
