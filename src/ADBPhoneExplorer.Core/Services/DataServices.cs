using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Models;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>Call log: <c>content://call_log/calls</c>.</summary>
public sealed class CallLogService : ContentRepository
{
    // In the call log the contact name column is called name (CallLog.Calls.CACHED_NAME = "name").
    // There is no cached_name column in the provider — a query with it fails on real devices.
    private static readonly string[] Projection =
    {
        "_id", "number", "name", "type", "date", "duration", "new"
    };

    /// <summary>Reduced projection for firmware that does not provide some columns.</summary>
    private static readonly string[] MinimalProjection =
    {
        "_id", "number", "type", "date", "duration"
    };

    public CallLogService(IDeviceTransport transport)
        : base(transport)
    {
    }

    public async Task<IReadOnlyList<CallLogEntry>> GetCallsAsync(
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        List<Android.ContentRow> rows;
        try
        {
            rows = await QueryAsync(
                "content://call_log/calls",
                Projection,
                where: null,
                cancellationToken,
                sort: "date DESC").ConfigureAwait(false);
        }
        catch (DeviceCommandException)
        {
            // The firmware does not provide name/new — read the minimum.
            rows = await QueryAsync(
                "content://call_log/calls",
                MinimalProjection,
                where: null,
                cancellationToken,
                sort: "date DESC").ConfigureAwait(false);
        }

        return rows
            .Select(row => new CallLogEntry
            {
                Id = row.GetLong("_id") ?? 0,
                Number = row.Get("number"),
                CachedName = row.Get("name") ?? row.Get("cached_name"),
                Type = row.GetInt("type") ?? 0,
                Date = FromUnixMillis(row.GetLong("date")),
                DurationSeconds = row.GetInt("duration") ?? 0,
                IsNew = row.GetBool("new")
            })
            .Where(entry => entry.Id > 0)
            .Take(limit)
            .ToList();
    }

    public async Task DeleteCallAsync(long id, CancellationToken cancellationToken = default)
    {
        var command = ContentCommandBuilder.Delete("content://call_log/calls", ContentCommandBuilder.WhereId(id));
        (await RunAsync(command, cancellationToken).ConfigureAwait(false)).ThrowIfFailed();
    }

    private static DateTimeOffset? FromUnixMillis(long? millis) =>
        millis is null or <= 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(millis.Value).ToLocalTime();
}

/// <summary>SMS messages: <c>content://sms</c>.</summary>
public sealed class MessagesService : ContentRepository
{
    private static readonly string[] Projection =
    {
        "_id", "address", "body", "type", "date", "read"
    };

    public MessagesService(IDeviceTransport transport)
        : base(transport)
    {
    }

    public async Task<IReadOnlyList<SmsMessage>> GetMessagesAsync(
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        var rows = await QueryAsync(
            "content://sms",
            Projection,
            where: null,
            cancellationToken,
            sort: "date DESC").ConfigureAwait(false);

        return rows
            .Select(row => new SmsMessage
            {
                Id = row.GetLong("_id") ?? 0,
                Address = row.Get("address"),
                Body = row.Get("body"),
                Type = row.GetInt("type") ?? 0,
                Date = FromUnixMillis(row.GetLong("date")),
                Read = row.GetBool("read")
            })
            .Where(message => message.Id > 0)
            .Take(limit)
            .ToList();
    }

    public async Task DeleteMessageAsync(long id, CancellationToken cancellationToken = default)
    {
        var command = ContentCommandBuilder.Delete("content://sms", ContentCommandBuilder.WhereId(id));
        (await RunAsync(command, cancellationToken).ConfigureAwait(false)).ThrowIfFailed();
    }

    /// <summary>
    /// Opens the SMS sending window on the phone with the number and text filled in.
    /// </summary>
    /// <remarks>
    /// Sending an SMS "silently" over ADB is not possible: <c>content insert</c> into
    /// <c>content://sms</c> only stores the message without sending it. So the application
    /// hands the task to the system messaging app through an intent — the user confirms sending
    /// on the phone.
    /// </remarks>
    public async Task ComposeSmsAsync(string number, string? body = null, CancellationToken cancellationToken = default)
    {
        var command = "am start -a android.intent.action.SENDTO -d " + ShellQuote.QuoteIfNeeded("sms:" + number);

        if (!string.IsNullOrWhiteSpace(body))
        {
            command += " --es sms_body " + ShellQuote.QuoteIfNeeded(body);
            command += " --ez exit_on_sent true";
        }

        (await RunAsync(command, cancellationToken).ConfigureAwait(false)).ThrowIfFailed();
    }

    private static DateTimeOffset? FromUnixMillis(long? millis) =>
        millis is null or <= 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(millis.Value).ToLocalTime();
}

/// <summary>Browser bookmarks: <c>content://browser/bookmarks</c>.</summary>
public sealed class BookmarksService : ContentRepository
{
    private static readonly string[] Projection = { "_id", "title", "url", "created", "visits" };

    public BookmarksService(IDeviceTransport transport)
        : base(transport)
    {
    }

    public async Task<IReadOnlyList<Bookmark>> GetBookmarksAsync(CancellationToken cancellationToken = default)
    {
        List<ContentRow> rows;
        try
        {
            rows = await QueryAsync("content://browser/bookmarks", Projection,
                where: "bookmark=1", cancellationToken).ConfigureAwait(false);
        }
        catch (DeviceCommandException)
        {
            // On modern Android the bookmarks provider is often missing — that is not an app error.
            return Array.Empty<Bookmark>();
        }

        return rows
            .Select(row => new Bookmark
            {
                Id = row.GetLong("_id") ?? 0,
                Title = row.Get("title"),
                Url = row.Get("url"),
                Created = row.GetLong("created") is > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(row.GetLong("created")!.Value).ToLocalTime()
                    : null,
                Visits = row.GetInt("visits") ?? 0
            })
            .Where(bookmark => bookmark.Id > 0)
            .ToList();
    }
}

/// <summary>Calendar events: <c>content://com.android.calendar/events</c>.</summary>
public sealed class OrganizerService : ContentRepository
{
    private static readonly string[] Projection =
    {
        "_id", "title", "description", "eventLocation", "dtstart", "dtend", "allDay", "eventTimezone"
    };

    public OrganizerService(IDeviceTransport transport)
        : base(transport)
    {
    }

    private static readonly string[] CalendarProjection =
    {
        "_id", "calendar_displayName", "account_name", "account_type", "calendar_access_level", "visible"
    };

    private static readonly string[] EventProjectionWithCalendar =
    {
        "_id", "title", "description", "eventLocation", "dtstart", "dtend", "allDay", "eventTimezone",
        "calendar_id"
    };

    /// <summary>Device calendar list (for choosing when creating an event).</summary>
    public async Task<IReadOnlyList<CalendarInfo>> GetCalendarsAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var rows = await QueryAsync("content://com.android.calendar/calendars", CalendarProjection,
                where: null, cancellationToken).ConfigureAwait(false);

            return rows
                .Select(row => new CalendarInfo
                {
                    Id = row.GetLong("_id") ?? 0,
                    DisplayName = row.Get("calendar_displayName"),
                    AccountName = row.Get("account_name"),
                    AccountType = row.Get("account_type"),
                    AccessLevel = row.GetInt("calendar_access_level") ?? 0,
                    IsVisible = row.GetBool("visible") != false
                })
                .Where(item => item.Id > 0)
                .OrderByDescending(item => item.IsDefaultCandidate)
                .ThenByDescending(item => item.AccessLevel)
                .ThenBy(item => item.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (DeviceCommandException)
        {
            return Array.Empty<CalendarInfo>();
        }
    }

    /// <summary>
    /// Creates an event on the phone. When no calendar is given, the first writable one is used.
    /// </summary>
    public async Task<long> CreateEventAsync(
        string title,
        DateTimeOffset start,
        DateTimeOffset end,
        bool allDay = false,
        string? location = null,
        string? description = null,
        long? calendarId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedCalendar = calendarId;

        if (resolvedCalendar is null or <= 0)
        {
            var calendars = await GetCalendarsAsync(cancellationToken).ConfigureAwait(false);
            resolvedCalendar = calendars
                .OrderByDescending(item => item.AccessLevel)
                .FirstOrDefault()?.Id;
        }

        if (resolvedCalendar is null or <= 0)
        {
            throw new DeviceCommandException(
                "content://com.android.calendar/calendars",
                null,
                Loc.T("На телефоне не найден календарь, доступный для записи. Создайте календарь в приложении «Календарь»."));
        }

        var startMillis = start.ToUnixTimeMilliseconds();
        var endMillis = end.ToUnixTimeMilliseconds();
        if (endMillis <= startMillis)
        {
            endMillis = startMillis + 3_600_000;
        }

        var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
        {
            ["calendar_id"] = ContentValue.Int(resolvedCalendar.Value),
            ["title"] = ContentValue.Str(title),
            ["description"] = ContentValue.Str(description ?? string.Empty),
            ["eventLocation"] = ContentValue.Str(location ?? string.Empty),
            ["dtstart"] = ContentValue.Long(startMillis),
            ["dtend"] = ContentValue.Long(endMillis),
            ["allDay"] = ContentValue.Int(allDay ? 1 : 0),
            ["eventTimezone"] = ContentValue.Str(TimeZoneInfo.Local.Id),
            ["hasAlarm"] = ContentValue.Int(0)
        };

        var command = ContentCommandBuilder.Insert("content://com.android.calendar/events", values);
        var result = await RunAsync(command, cancellationToken).ConfigureAwait(false);
        ThrowIfFailedWithHint(result, Loc.T("создание события"));

        var created = ContentInsertResult.TryParseId(result.Output);
        if (created is not null)
        {
            return created.Value;
        }

        // Firmware like Samsung does not print the new row URI: the event is looked up by values.
        var after = await QueryAsync("content://com.android.calendar/events",
                new[] { "_id", "title", "dtstart" }, where: "deleted=0", cancellationToken, sort: "_id DESC")
            .ConfigureAwait(false);

        var found = after.FirstOrDefault(row =>
            row.GetLong("dtstart") == startMillis
            && string.Equals(row.Get("title"), title, StringComparison.Ordinal));

        return found?.GetLong("_id") ?? 0;
    }

    public async Task<IReadOnlyList<CalendarEvent>> GetEventsAsync(
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        List<ContentRow> rows;
        // Deleted events stay in the table with deleted=1 (cleaned up by sync),
        // so only the actual events are shown in the application.
        try
        {
            rows = await QueryAsync("content://com.android.calendar/events", EventProjectionWithCalendar,
                where: "deleted=0", cancellationToken, sort: "dtstart ASC").ConfigureAwait(false);
        }
        catch (DeviceCommandException)
        {
            try
            {
                rows = await QueryAsync("content://com.android.calendar/events", EventProjectionWithCalendar,
                    where: null, cancellationToken, sort: "dtstart ASC").ConfigureAwait(false);
            }
            catch (DeviceCommandException)
            {
                try
                {
                    rows = await QueryAsync("content://com.android.calendar/events", Projection,
                        where: null, cancellationToken, sort: "dtstart ASC").ConfigureAwait(false);
                }
                catch (DeviceCommandException)
                {
                    return Array.Empty<CalendarEvent>();
                }
            }
        }

        return rows
            .Select(row => new CalendarEvent
            {
                Id = row.GetLong("_id") ?? 0,
                Title = row.Get("title"),
                Description = row.Get("description"),
                Location = row.Get("eventLocation"),
                StartMillis = row.GetLong("dtstart") ?? 0,
                EndMillis = row.GetLong("dtend") ?? 0,
                AllDay = row.GetBool("allDay"),
                TimeZone = row.Get("eventTimezone"),
                CalendarId = row.GetLong("calendar_id") ?? 0
            })
            .Where(item => item.Id > 0)
            .Take(limit)
            .ToList();
    }
}
