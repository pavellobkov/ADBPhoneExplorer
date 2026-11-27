using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Models;

/// <summary>Запись журнала вызовов (<c>content://call_log/calls</c>).</summary>
public sealed class CallLogEntry
{
    public long Id { get; set; }

    public string? Number { get; set; }

    public string? CachedName { get; set; }

    /// <summary>1 — входящий, 2 — исходящий, 3 — пропущенный, 4 — голосовая почта, 5 — отклонённый, 6 — заблокированный.</summary>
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

/// <summary>Короткое сообщение SMS (<c>content://sms</c>).</summary>
public sealed class SmsMessage
{
    public long Id { get; set; }

    public string? Address { get; set; }

    public string? Body { get; set; }

    /// <summary>1 — входящее, 2 — исходящее, 3 — черновик, 4 — исходящее (очередь), 5 — ошибка, 6 — ожидание.</summary>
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

/// <summary>Закладка браузера (<c>content://browser/bookmarks</c>).</summary>
public sealed class Bookmark
{
    public long Id { get; set; }

    public string? Title { get; set; }

    public string? Url { get; set; }

    public DateTimeOffset? Created { get; set; }

    public int Visits { get; set; }

    public string Display => string.IsNullOrWhiteSpace(Title) ? Url ?? string.Empty : Title!;
}

/// <summary>Событие календаря (<c>content://com.android.calendar/events</c>).</summary>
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

    /// <summary>Идентификатор календаря (<c>calendar_id</c>).</summary>
    public long CalendarId { get; set; }

    /// <summary>Название календаря (если известно).</summary>
    public string? CalendarName { get; set; }

    public DateTimeOffset? Start =>
        StartMillis <= 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(StartMillis).ToLocalTime();

    public DateTimeOffset? End =>
        EndMillis <= 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(EndMillis).ToLocalTime();

    public string WhenText => Start is null ? "—" : Start.Value.ToString("dd.MM.yyyy HH:mm");
}

/// <summary>Календарь на телефоне (таблица <c>calendars</c> провайдера календаря).</summary>
public sealed class CalendarInfo
{
    public long Id { get; set; }

    public string? DisplayName { get; set; }

    public string? AccountName { get; set; }

    public string? AccountType { get; set; }

    /// <summary>Уровень доступа: 500 и выше — можно добавлять события.</summary>
    public int AccessLevel { get; set; }

    /// <summary>Календарь включён в приложении «Календарь».</summary>
    public bool IsVisible { get; set; } = true;

    /// <summary>
    /// Локальный календарь («My calendar») — самый ожидаемый вариант по умолчанию,
    /// как в MyPhoneExplorer. Служебные локальные календари (дни рождения контактов)
    /// и календари аккаунтов идут после него.
    /// </summary>
    public bool IsDefaultCandidate =>
        IsWritable
        && string.Equals(AccountType, "LOCAL", StringComparison.OrdinalIgnoreCase)
        && !LooksLikeContactsCalendar;

    private bool LooksLikeContactsCalendar =>
        (DisplayName ?? string.Empty).Contains("Contacts", StringComparison.OrdinalIgnoreCase)
        || (DisplayName ?? string.Empty).Contains("Birthday", StringComparison.OrdinalIgnoreCase)
        || (AccountName ?? string.Empty).Contains("samsungbirthday", StringComparison.OrdinalIgnoreCase);

    /// <summary>В этот календарь разрешено писать.</summary>
    public bool IsWritable => AccessLevel >= 500;

    public string Label => string.IsNullOrWhiteSpace(AccountName)
        ? DisplayName ?? $"#{Id}"
        : $"{DisplayName ?? $"#{Id}"} — {AccountName}";
}

/// <summary>Сведения об устройстве, полученные через <c>getprop</c> и <c>dumpsys</c>.</summary>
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

/// <summary>Отчёт о прогрессе длительной операции ADB-сессии.</summary>
public sealed class ProgressReport
{
    public ProgressReport(string message, double? percent = null)
    {
        Message = message;
        Percent = percent;
    }

    public string Message { get; }

    /// <summary>0..100, если известно.</summary>
    public double? Percent { get; }
}
