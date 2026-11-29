using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Models;

/// <summary>Call log entry (<c>content://call_log/calls</c>).</summary>
public sealed class CallLogEntry
{
    public long Id { get; set; }

    public string? Number { get; set; }

    public string? CachedName { get; set; }

    /// <summary>1 — incoming, 2 — outgoing, 3 — missed, 4 — voicemail, 5 — rejected, 6 — blocked.</summary>
    public int Type { get; set; }

    public DateTimeOffset? Date { get; set; }

    public int DurationSeconds { get; set; }

    public bool IsNew { get; set; }

    public string DirectionText => Type switch
    {
        1 => Loc.T("Входящий"),
        2 => Loc.T("Исходящий"),
        3 => Loc.T("Пропущенный"),
        4 => Loc.T("Голосовая почта"),
        5 => Loc.T("Отклонённый"),
        6 => Loc.T("Заблокированный"),
        _ => Loc.T("Другой")
    };

    public string ContactDisplay =>
        !string.IsNullOrWhiteSpace(CachedName) ? CachedName! : Number ?? string.Empty;

    public string DurationText => DurationSeconds <= 0
        ? "—"
        : TimeSpan.FromSeconds(DurationSeconds).ToString(@"mm\:ss");

    public string DateText => Date?.ToString("dd.MM.yyyy HH:mm") ?? "—";
}

/// <summary>Short SMS message (<c>content://sms</c>).</summary>
public sealed class SmsMessage
{
    public long Id { get; set; }

    public string? Address { get; set; }

    public string? Body { get; set; }

    /// <summary>Sender/recipient name from the address book (filled in when the list is loaded).</summary>
    public string? ContactName { get; set; }

    /// <summary>«Name (number)» if the name is found, otherwise the number.</summary>
    public string ContactDisplay => string.IsNullOrWhiteSpace(ContactName)
        ? Address ?? "—"
        : ContactName + " (" + (Address ?? "—") + ")";

    /// <summary>1 — incoming, 2 — outgoing, 3 — draft, 4 — outgoing (queued), 5 — failed, 6 — pending.</summary>
    public int Type { get; set; }

    public DateTimeOffset? Date { get; set; }

    public bool Read { get; set; }

    public string DirectionText => Type switch
    {
        1 => Loc.T("Входящее"),
        2 => Loc.T("Исходящее"),
        3 => Loc.T("Черновик"),
        4 => Loc.T("Очередь"),
        5 => Loc.T("Ошибка"),
        _ => Loc.T("Другое")
    };

    public string DateText => Date?.ToString("dd.MM.yyyy HH:mm") ?? "—";

    public string Preview
    {
        get
        {
            var body = (Body ?? string.Empty).Replace("\r", " ").Replace("\n", " ");
            return body.Length <= 90 ? body : body[..90] + "…";
        }
    }
}

/// <summary>Browser bookmark (<c>content://browser/bookmarks</c>).</summary>
public sealed class Bookmark
{
    public long Id { get; set; }

    public string? Title { get; set; }

    public string? Url { get; set; }

    public DateTimeOffset? Created { get; set; }

    public int Visits { get; set; }

    public string Display => string.IsNullOrWhiteSpace(Title) ? Url ?? string.Empty : Title!;
}

/// <summary>Calendar event (<c>content://com.android.calendar/events</c>).</summary>
public sealed class CalendarEvent
{
    public long Id { get; set; }

    public string? Title { get; set; }

    public string? Description { get; set; }

    public string? Location { get; set; }

    public long StartMillis { get; set; }

    public long EndMillis { get; set; }

    public bool AllDay { get; set; }

    public string? TimeZone { get; set; }

    /// <summary>Calendar identifier (<c>calendar_id</c>).</summary>
    public long CalendarId { get; set; }

    /// <summary>Calendar name (if known).</summary>
    public string? CalendarName { get; set; }

    public DateTimeOffset? Start =>
        StartMillis <= 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(StartMillis).ToLocalTime();

    public DateTimeOffset? End =>
        EndMillis <= 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(EndMillis).ToLocalTime();

    public string WhenText => Start is null ? "—" : Start.Value.ToString("dd.MM.yyyy HH:mm");
}

/// <summary>Calendar on the phone (<c>calendars</c> table of the calendar provider).</summary>
public sealed class CalendarInfo
{
    public long Id { get; set; }

    public string? DisplayName { get; set; }

    public string? AccountName { get; set; }

    public string? AccountType { get; set; }

    /// <summary>Access level: 500 and above — events can be added.</summary>
    public int AccessLevel { get; set; }

    /// <summary>The calendar is enabled in the «Calendar» app.</summary>
    public bool IsVisible { get; set; } = true;

    /// <summary>
    /// Local calendar («My calendar») — the most expected default choice,
    /// as in MyPhoneExplorer. Service local calendars (contact birthdays)
    /// and account calendars come after it.
    /// </summary>
    public bool IsDefaultCandidate =>
        IsWritable
        && string.Equals(AccountType, "LOCAL", StringComparison.OrdinalIgnoreCase)
        && !LooksLikeContactsCalendar;

    private bool LooksLikeContactsCalendar =>
        (DisplayName ?? string.Empty).Contains("Contacts", StringComparison.OrdinalIgnoreCase)
        || (DisplayName ?? string.Empty).Contains("Birthday", StringComparison.OrdinalIgnoreCase)
        || (AccountName ?? string.Empty).Contains("samsungbirthday", StringComparison.OrdinalIgnoreCase);

    /// <summary>Writing to this calendar is allowed.</summary>
    public bool IsWritable => AccessLevel >= 500;

    public string Label => string.IsNullOrWhiteSpace(AccountName)
        ? DisplayName ?? $"#{Id}"
        : $"{DisplayName ?? $"#{Id}"} — {AccountName}";
}

/// <summary>Device information obtained via <c>getprop</c> and <c>dumpsys</c>.</summary>
public sealed class DeviceInfo
{
    public string? Serial { get; set; }

    public string? Manufacturer { get; set; }

    public string? Model { get; set; }

    public string? AndroidVersion { get; set; }

    public string? ApiLevel { get; set; }

    public string? BuildId { get; set; }

    public string? BuildFingerprint { get; set; }

    public string? CpuAbi { get; set; }

    public string? Locale { get; set; }

    public string? ProductName { get; set; }

    public int? BatteryLevel { get; set; }

    public bool? BatteryCharging { get; set; }

    public string? BatteryStatus { get; set; }

    public string? BatteryTemperature { get; set; }

    public string? ScreenResolution { get; set; }

    public string? Imei { get; set; }

    public string? SimOperator { get; set; }

    public string? PhoneNumber { get; set; }

    public string? StorageTotal { get; set; }

    public string? StorageFree { get; set; }

    public string? DisplayName
    {
        get
        {
            var manufacturer = Manufacturer?.Trim();
            var model = Model?.Trim();
            if (string.IsNullOrWhiteSpace(model))
            {
                return Serial ?? "Android";
            }

            if (!string.IsNullOrWhiteSpace(manufacturer) &&
                !model.StartsWith(manufacturer, StringComparison.OrdinalIgnoreCase))
            {
                return manufacturer + " " + model;
            }

            return model;
        }
    }

    public string ConnectionSummary =>
        $"Android {AndroidVersion ?? "?"} (API {ApiLevel ?? "?"})";
}

/// <summary>Progress report for a long-running ADB session operation.</summary>
public sealed class ProgressReport
{
    public ProgressReport(string message, double? percent = null)
    {
        Message = message;
        Percent = percent;
    }

    public string Message { get; }

    /// <summary>0..100, if known.</summary>
    public double? Percent { get; }
}
