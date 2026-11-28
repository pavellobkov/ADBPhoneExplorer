using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Services;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>The view model of the "New event" window.</summary>
public sealed partial class CalendarEventViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly DateTime _initialDate;

    public CalendarEventViewModel(AppServices services, DateTime date)
    {
        _services = services;
        _initialDate = date.Date;

        var start = _initialDate.AddHours(Math.Clamp(DateTime.Now.Hour + 1, 8, 20));
        StartDate = _initialDate;
        StartTime = start.ToString("HH:mm");
        EndTime = start.AddHours(1).ToString("HH:mm");
        _selectedCalendar = null;
    }

    public event EventHandler? CloseRequested;

    /// <summary>The event was created on the phone (the window closes successfully).</summary>
    public bool Saved { get; private set; }

    public ObservableCollection<CalendarChoice> Calendars { get; } = new();

    [ObservableProperty]
    private string _title = string.Empty;

    /// <summary>
    /// Start date. <see cref="DateTime"/> — the type of <c>CalendarDatePicker.SelectedDate</c>;
    /// any other type makes the binding throw <c>InvalidCastException</c>.
    /// </summary>
    [ObservableProperty]
    private DateTime? _startDate;

    [ObservableProperty]
    private string _startTime = "09:00";

    [ObservableProperty]
    private string _endTime = "10:00";

    [ObservableProperty]
    private bool _allDay;

    [ObservableProperty]
    private string _location = string.Empty;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private CalendarChoice? _selectedCalendar;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>Loads the list of device calendars.</summary>
    public async Task LoadAsync()
    {
        var organizer = _services.Session.Organizer;
        if (organizer is null)
        {
            StatusText = Loc.T("Телефон не подключён — список календарей недоступен.");
            return;
        }

        IsBusy = true;
        try
        {
            var calendars = await organizer.GetCalendarsAsync().ConfigureAwait(true);
            Calendars.Clear();
            foreach (var calendar in calendars)
            {
                Calendars.Add(new CalendarChoice(calendar.Id, calendar.Label, calendar.IsWritable));
            }

            SelectedCalendar = Calendars.FirstOrDefault(item => item.IsWritable) ?? Calendars.FirstOrDefault();

            StatusText = Calendars.Count == 0
                ? Loc.T("Календари не найдены — событие будет создано в календаре по умолчанию.")
                : Loc.T("Календарей: {0}", Calendars.Count);
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Не удалось получить список календарей: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Saves the event to the phone.</summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Title))
        {
            StatusText = Loc.T("Введите название события.");
            return;
        }

        var organizer = _services.Session.Organizer;
        if (organizer is null)
        {
            StatusText = Loc.T("Телефон не подключён.");
            return;
        }

        if (!TryBuildRange(out var start, out var end, out var error))
        {
            StatusText = error;
            return;
        }

        IsBusy = true;
        StatusText = Loc.T("Сохранение события на телефон…");

        try
        {
            await organizer.CreateEventAsync(
                Title.Trim(),
                start,
                end,
                AllDay,
                string.IsNullOrWhiteSpace(Location) ? null : Location.Trim(),
                string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
                SelectedCalendar?.Id).ConfigureAwait(true);

            Saved = true;
            StatusText = Loc.T("Событие добавлено");
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Не удалось добавить событие: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Builds the time interval from the window fields.</summary>
    public bool TryBuildRange(out DateTimeOffset start, out DateTimeOffset end, out string error)
    {
        start = default;
        end = default;
        error = string.Empty;

        var date = (StartDate ?? _initialDate).Date;

        if (AllDay)
        {
            start = new DateTimeOffset(date, TimeZoneInfo.Local.GetUtcOffset(date));
            end = start.AddDays(1);
            return true;
        }

        if (!TryParseTime(StartTime, out var startTime))
        {
            error = Loc.T("Неверное время начала. Укажите часы и минуты, например 09:30.");
            return false;
        }

        if (!TryParseTime(EndTime, out var endTime))
        {
            error = Loc.T("Неверное время окончания. Укажите часы и минуты, например 10:30.");
            return false;
        }

        var startLocal = date + startTime;
        var endLocal = date + endTime;
        if (endLocal <= startLocal)
        {
            endLocal = startLocal.AddHours(1);
        }

        start = new DateTimeOffset(startLocal, TimeZoneInfo.Local.GetUtcOffset(startLocal));
        end = new DateTimeOffset(endLocal, TimeZoneInfo.Local.GetUtcOffset(endLocal));
        return true;
    }

    /// <summary>Parses the time typed on the keyboard (see <see cref="TimeInputParser"/>).</summary>
    public static bool TryParseTime(string? text, out TimeSpan time) =>
        TimeInputParser.TryParse(text, out time);

    [RelayCommand]
    private void Cancel()
    {
        StatusText = Loc.T("Отменено");
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task RefreshCalendarsAsync() => await LoadAsync().ConfigureAwait(true);

    /// <summary>A stand-in calendar for tests/demo mode.</summary>
    public void UseCalendar(CalendarInfo info) =>
        Calendars.Add(new CalendarChoice(info.Id, info.Label, info.IsWritable));
}
