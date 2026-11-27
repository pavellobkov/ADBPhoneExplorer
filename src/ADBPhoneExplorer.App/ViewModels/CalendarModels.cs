using System.Collections.ObjectModel;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Models;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>Одно событие внутри дня календаря (строка в ячейке месяца).</summary>
public sealed class CalendarDayEvent
{
    public CalendarDayEvent(CalendarEvent source)
    {
        Source = source;
    }

    public CalendarEvent Source { get; }

    public string Title => string.IsNullOrWhiteSpace(Source.Title) ? Loc.T("(без названия)") : Source.Title!;

    /// <summary>Время начала: «14:30» или пустая строка для событий на весь день.</summary>
    public string TimeText => Source.AllDay || Source.Start is null
        ? string.Empty
        : Source.Start.Value.ToString("HH:mm");

    public bool IsAllDay => Source.AllDay;

    public string Tooltip
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(TimeText))
            {
                parts.Add(TimeText);
            }

            parts.Add(Title);

            if (!string.IsNullOrWhiteSpace(Source.Location))
            {
                parts.Add(Source.Location!);
            }

            return string.Join(" — ", parts);
        }
    }
}

/// <summary>Ячейка месяца: один день с событиями.</summary>
public sealed class CalendarDayCell
{
    public CalendarDayCell(DateTime date, bool isCurrentMonth, bool isToday)
    {
        Date = date;
        IsCurrentMonth = isCurrentMonth;
        IsToday = isToday;
    }

    public DateTime Date { get; }

    public bool IsCurrentMonth { get; }

    public bool IsToday { get; }

    public string DayNumber => Date.Day.ToString();

    public ObservableCollection<CalendarDayEvent> Events { get; } = new();

    /// <summary>Сколько событий не поместилось в ячейку («ещё N»).</summary>
    public int HiddenCount { get; set; }

    public string HiddenText => HiddenCount > 0 ? Loc.T("ещё {0}", HiddenCount) : string.Empty;

    public bool HasHidden => HiddenCount > 0;

    public string Header => Date.ToString("dddd, dd MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture);
}

/// <summary>Строка месяца: номер недели и семь дней (понедельник — воскресенье).</summary>
public sealed class CalendarWeekRow
{
    public CalendarWeekRow(int weekNumber, IReadOnlyList<CalendarDayCell> days)
    {
        WeekNumber = weekNumber;
        Days = days;
    }

    public int WeekNumber { get; }

    public string WeekNumberText => WeekNumber.ToString();

    public IReadOnlyList<CalendarDayCell> Days { get; }

    /// <summary>Понедельник … воскресенье (для UniformGrid из семи ячеек).</summary>
    public CalendarDayCell Monday => Days[0];

    public CalendarDayCell Tuesday => Days[1];

    public CalendarDayCell Wednesday => Days[2];

    public CalendarDayCell Thursday => Days[3];

    public CalendarDayCell Friday => Days[4];

    public CalendarDayCell Saturday => Days[5];

    public CalendarDayCell Sunday => Days[6];
}

/// <summary>Строка выбора календаря в диалоге создания события.</summary>
public sealed record CalendarChoice(long Id, string Label, bool IsWritable)
{
    public override string ToString() => Label;
}
