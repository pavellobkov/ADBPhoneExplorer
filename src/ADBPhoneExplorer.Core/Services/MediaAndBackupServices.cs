using System.Globalization;
using System.Text;
using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Security;
using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Models;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>
/// Contact photos (mimetype=photo row, BLOB in data15).
/// </summary>
/// <remarks>
/// Reading: <c>content read</c> on the phone writes the BLOB into a file, then the file is pulled over ADB.
/// Writing: a direct <c>content update</c> cannot transfer binary data — the command line
/// is not meant for BLOBs, so the photo is written via a vCard import with PHOTO:
/// the file is uploaded to the phone and opened with the system contacts app,
/// which stores the picture in data15 itself (the user confirms the import on the phone).
/// </remarks>
public sealed class ContactsPhotoService : ContentRepository
{
    private const string RemotePhoto = "/sdcard/Download/mpe_photo.bin";
    private const string RemoteVCard = "/sdcard/Download/mpe_photo.vcf";

    private readonly string _cacheDirectory;

    public ContactsPhotoService(IDeviceTransport transport, string? cacheDirectory = null)
        : base(transport)
    {
        _cacheDirectory = cacheDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "ADBPhoneExplorer", "photos");
    }

    /// <summary>Local photo cache directory (for contacts whose pictures are already downloaded).</summary>
    public string CacheDirectory => _cacheDirectory;

    /// <summary>Reads the photo from the cache (decrypting it); null — if there is no cache entry.</summary>
    public byte[]? TryLoadCachedPhoto(long rawContactId)
    {
        var path = FindCachedPhoto(rawContactId);
        if (path is null)
        {
            return null;
        }

        try
        {
            return CacheCipher.Decrypt(File.ReadAllBytes(path));
        }
        catch (Exception)
        {
            // Corrupted/outdated cache — assume there is no photo.
            return null;
        }
    }

    /// <summary>Path to the contact's cached photo, if there is one.</summary>
    public string? FindCachedPhoto(long rawContactId)
    {
        if (!Directory.Exists(_cacheDirectory))
        {
            return null;
        }

        foreach (var extension in new[] { "png", "jpg", "webp" })
        {
            var candidate = Path.Combine(_cacheDirectory, $"{rawContactId}.{extension}");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Finds the photo row of a contact.</summary>
    public async Task<long?> FindPhotoDataIdAsync(long rawContactId, CancellationToken cancellationToken = default)
    {
        var rows = await QueryAsync(
            ContactsContract.DataUri,
            new[] { "_id", "mimetype" },
            ContentCommandBuilder.WhereRawContact(rawContactId),
            cancellationToken).ConfigureAwait(false);

        return rows
            .FirstOrDefault(row => string.Equals(row.Get("mimetype"), ContactsContract.Mimetype.Photo,
                StringComparison.OrdinalIgnoreCase))
            ?.GetLong("_id");
    }

    /// <summary>true if the contact has a photo.</summary>
    public async Task<bool> HasPhotoAsync(long rawContactId, CancellationToken cancellationToken = default) =>
        await FindPhotoDataIdAsync(rawContactId, cancellationToken).ConfigureAwait(false) is not null;

    /// <summary>
    /// Downloads the contact's photo into a local file. Returns the path or <c>null</c> if there is no photo.
    /// </summary>
    public async Task<string?> DownloadPhotoAsync(
        long rawContactId,
        string localPath,
        CancellationToken cancellationToken = default)
    {
        var dataId = await FindPhotoDataIdAsync(rawContactId, cancellationToken).ConfigureAwait(false);
        if (dataId is null)
        {
            // The cache is checked by the calling code (TryLoadCachedPhoto): the cache file is encrypted.
            return null;
        }

        // Firmwares expose the BLOB differently: try several URIs.
        var uris = new List<string>
        {
            $"{ContactsContract.DataUri}/{dataId.Value}",
        };

        if (await FindContactIdAsync(rawContactId, cancellationToken).ConfigureAwait(false) is { } contactId)
        {
            uris.Add($"{ContactsContract.ContactsUri}/{contactId}/photo");
        }

        foreach (var uri in uris)
        {
            if (await TryReadBlobAsync(uri, localPath, cancellationToken).ConfigureAwait(false))
            {
                RememberInCache(rawContactId, localPath);
                return File.Exists(localPath) ? localPath : null;
            }
        }

        // The firmware does not expose photos over ADB (for example, Samsung) — the calling code will check the cache.
        return null;
    }

    /// <summary>Tries to dump the BLOB at the given URI; true — if the file is really non-empty.</summary>
    private async Task<bool> TryReadBlobAsync(string uri, string localPath, CancellationToken cancellationToken)
    {
        try
        {
            // content read writes the BLOB into a file on the device — binary data is not corrupted by the pty.
            var command = "content read --uri " + ShellQuote.QuoteIfNeeded(uri) + " > " + RemotePhoto;
            var result = await RunAsync(command, cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                return false;
            }

            await Transport.PullFileAsync(RemotePhoto, localPath, cancellationToken).ConfigureAwait(false);
            await RunAsync("rm -f " + RemotePhoto, cancellationToken).ConfigureAwait(false);

            return File.Exists(localPath) && new FileInfo(localPath).Length > 64;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void RememberInCache(long rawContactId, string localPath)
    {
        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            var extension = Path.GetExtension(localPath).TrimStart('.').ToLowerInvariant();
            var target = Path.Combine(_cacheDirectory, $"{rawContactId}.{(extension.Length == 0 ? "png" : extension)}");

            // A photo is personal data: we write it to the cache encrypted (the key is bound to the user).
            File.WriteAllBytes(target, CacheCipher.Encrypt(File.ReadAllBytes(localPath)));
        }
        catch (Exception)
        {
            // The cache is an optional optimization.
        }
    }

    private async Task<long?> FindContactIdAsync(long rawContactId, CancellationToken cancellationToken)
    {
        var rows = await QueryAsync(
            ContactsContract.RawContactsUri,
            new[] { "_id", "contact_id" },
            ContentCommandBuilder.WhereId(rawContactId),
            cancellationToken).ConfigureAwait(false);

        return rows.FirstOrDefault()?.GetLong("contact_id");
    }

    /// <summary>
    /// Writes the contact's photo via vCard import. Returns the phone's response text.
    /// </summary>
    public async Task<string> ImportPhotoAsync(
        Contact contact,
        string localImagePath,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(localImagePath))
        {
            throw new FileNotFoundException(Loc.T("Файл не найден: {0}", localImagePath), localImagePath);
        }

        var vcard = BuildPhotoVCard(contact, localImagePath);
        var localVCard = Path.Combine(Path.GetTempPath(), "mpe_photo_" + Guid.NewGuid().ToString("N") + ".vcf");

        try
        {
            await File.WriteAllTextAsync(localVCard, vcard, new UTF8Encoding(false), cancellationToken)
                .ConfigureAwait(false);
            await Transport.PushFileAsync(localVCard, RemoteVCard, cancellationToken).ConfigureAwait(false);

            var command = "am start -a android.intent.action.VIEW -d " +
                          ShellQuote.QuoteIfNeeded("file://" + RemoteVCard) + " -t text/x-vcard";
            var result = await RunAsync(command, cancellationToken).ConfigureAwait(false);
            result.ThrowIfFailed();
            return result.Output.Trim();
        }
        finally
        {
            if (File.Exists(localVCard))
            {
                File.Delete(localVCard);
            }
        }
    }

    /// <summary>Builds a vCard 3.0 with an embedded photo (PHOTO;ENCODING=b).</summary>
    public static string BuildPhotoVCard(Contact contact, string imagePath)
    {
        var base64 = Convert.ToBase64String(File.ReadAllBytes(imagePath));
        var extension = Path.GetExtension(imagePath).TrimStart('.').ToUpperInvariant();
        var type = extension switch
        {
            "PNG" => "PNG",
            "GIF" => "GIF",
            "WEBP" => "WEBP",
            _ => "JPEG"
        };

        var sb = new StringBuilder();
        sb.Append("BEGIN:VCARD\r\n");
        sb.Append("VERSION:3.0\r\n");
        sb.Append("FN:").Append(Escape(contact.EffectiveDisplayName)).Append("\r\n");
        sb.Append("N:").Append(Escape(contact.LastName ?? string.Empty))
            .Append(';').Append(Escape(contact.FirstName ?? string.Empty))
            .Append(";;;\r\n");

        foreach (var phone in contact.Phones.Where(phone => !phone.IsEmpty))
        {
            sb.Append("TEL;TYPE=CELL:").Append(Escape(phone.Number)).Append("\r\n");
        }

        var prefix = "PHOTO;ENCODING=b;TYPE=" + type + ":";

        // vCard lines must not exceed 74 characters together with the property name,
        // so the first line is shorter and the continuations start with a space.
        const int lineLimit = 74;
        sb.Append(prefix);

        var capacity = lineLimit - prefix.Length;
        var position = 0;
        var first = true;

        while (position < base64.Length)
        {
            if (!first)
            {
                sb.Append("\r\n ");
                capacity = lineLimit - 1;
            }

            var take = Math.Min(capacity, base64.Length - position);
            sb.Append(base64, position, take);
            position += take;
            first = false;
        }

        sb.Append("\r\nEND:VCARD\r\n");
        return sb.ToString();
    }

    private static string Escape(string? value) => (value ?? string.Empty)
        .Replace("\\", "\\\\")
        .Replace(";", "\\;")
        .Replace(",", "\\,")
        .Replace("\r\n", "\\n")
        .Replace("\n", "\\n");
}

/// <summary>SMS backup and restore (<c>content://sms</c>).</summary>
public sealed class SmsBackupService : ContentRepository
{
    private static readonly string[] Projection = { "_id", "address", "body", "type", "date", "read" };

    public SmsBackupService(IDeviceTransport transport)
        : base(transport)
    {
    }

    /// <summary>Reads all messages (without any limit on the count).</summary>
    public async Task<IReadOnlyList<SmsMessage>> ReadAllAsync(CancellationToken cancellationToken = default)
    {
        var rows = await QueryAsync(
            "content://sms",
            Projection,
            where: null,
            cancellationToken,
            sort: "date ASC").ConfigureAwait(false);

        return rows
            .Select(row => new SmsMessage
            {
                Id = row.GetLong("_id") ?? 0,
                Address = row.Get("address"),
                Body = row.Get("body"),
                Type = row.GetInt("type") ?? 1,
                Date = row.GetLong("date") is > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(row.GetLong("date")!.Value).ToLocalTime()
                    : null,
                Read = row.GetBool("read")
            })
            .Where(message => message.Id > 0)
            .ToList();
    }

    /// <summary>Serializes messages into JSON (own format, compatible with import).</summary>
    public static string ExportJson(IEnumerable<SmsMessage> messages)
    {
        var payload = new SmsBackupFile
        {
            ExportedAt = DateTimeOffset.Now,
            Messages = messages.Select(message => new SmsBackupEntry
            {
                Address = message.Address,
                Body = message.Body,
                Type = message.Type,
                Date = message.Date?.ToUnixTimeMilliseconds() ?? 0,
                Read = message.Read
            }).ToList()
        };

        return System.Text.Json.JsonSerializer.Serialize(payload, JsonOptions);
    }

    /// <summary>Parses the backup JSON.</summary>
    public static List<SmsMessage> ImportJson(string json)
    {
        var payload = System.Text.Json.JsonSerializer.Deserialize<SmsBackupFile>(json, JsonOptions);
        if (payload?.Messages is null)
        {
            return new List<SmsMessage>();
        }

        return payload.Messages.Select(entry => new SmsMessage
        {
            Address = entry.Address,
            Body = entry.Body,
            Type = entry.Type,
            Date = entry.Date > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(entry.Date).ToLocalTime() : null,
            Read = entry.Read
        }).ToList();
    }

    /// <summary>Writes the messages back to the phone via <c>content insert</c>.</summary>
    public async Task<int> RestoreAsync(
        IEnumerable<SmsMessage> messages,
        IProgress<ProgressReport>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var list = messages.Where(m => !string.IsNullOrWhiteSpace(m.Address) || !string.IsNullOrWhiteSpace(m.Body))
            .ToList();
        var done = 0;

        foreach (var message in list)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["address"] = ContentValue.Str(message.Address ?? string.Empty),
                ["body"] = ContentValue.Str(message.Body ?? string.Empty),
                ["type"] = ContentValue.Int(message.Type <= 0 ? 1 : message.Type),
                ["date"] = ContentValue.Long(message.Date?.ToUnixTimeMilliseconds() ?? DateTimeOffset.Now.ToUnixTimeMilliseconds()),
                ["read"] = ContentValue.Int(message.Read ? 1 : 0)
            };

            var result = await RunAsync(ContentCommandBuilder.Insert("content://sms", values), cancellationToken)
                .ConfigureAwait(false);
            result.ThrowIfFailed();

            done++;
            progress?.Report(new ProgressReport(
                Loc.T("Восстановление SMS: {0} из {1}", done, list.Count),
                100.0 * done / Math.Max(1, list.Count)));
        }

        return done;
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
    };

    private sealed class SmsBackupFile
    {
        public DateTimeOffset ExportedAt { get; set; }

        public List<SmsBackupEntry> Messages { get; set; } = new();
    }

    private sealed class SmsBackupEntry
    {
        public string? Address { get; set; }

        public string? Body { get; set; }

        public int Type { get; set; }

        public long Date { get; set; }

        public bool Read { get; set; }
    }
}

/// <summary>Calendar backup and restore (iCalendar).</summary>
public sealed class CalendarBackupService : ContentRepository
{
    private static readonly string[] EventProjection =
    {
        "_id", "title", "description", "eventLocation", "dtstart", "dtend", "allDay", "eventTimezone"
    };

    private static readonly string[] CalendarProjection =
    {
        "_id", "calendar_displayName", "account_name", "account_type", "calendar_access_level"
    };

    public CalendarBackupService(IDeviceTransport transport)
        : base(transport)
    {
    }

    public async Task<IReadOnlyList<CalendarEvent>> ReadAllAsync(CancellationToken cancellationToken = default)
    {
        var rows = await QueryAsync(
            "content://com.android.calendar/events",
            EventProjection,
            where: null,
            cancellationToken,
            sort: "dtstart ASC").ConfigureAwait(false);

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
                TimeZone = row.Get("eventTimezone")
            })
            .Where(item => item.Id > 0)
            .ToList();
    }

    /// <summary>The first writable calendar.</summary>
    public async Task<long?> ResolveWritableCalendarIdAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var rows = await QueryAsync(
                "content://com.android.calendar/calendars",
                CalendarProjection,
                where: null,
                cancellationToken).ConfigureAwait(false);

            var candidate = rows
                .OrderByDescending(row => row.GetInt("calendar_access_level") ?? 0)
                .FirstOrDefault();

            return candidate?.GetLong("_id");
        }
        catch (DeviceCommandException)
        {
            return null;
        }
    }

    /// <summary>Export to the iCalendar format (.ics).</summary>
    public static string ExportICal(IEnumerable<CalendarEvent> events)
    {
        var sb = new StringBuilder();
        sb.Append("BEGIN:VCALENDAR\r\n");
        sb.Append("VERSION:2.0\r\n");
        sb.Append("PRODID:-//ADB Phone Explorer//Calendar backup//RU\r\n");
        sb.Append("CALSCALE:GREGORIAN\r\n");

        foreach (var item in events)
        {
            var start = item.StartMillis > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(item.StartMillis).ToUniversalTime()
                : DateTimeOffset.UtcNow;
            var end = item.EndMillis > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(item.EndMillis).ToUniversalTime()
                : start.AddHours(1);

            sb.Append("BEGIN:VEVENT\r\n");
            sb.Append("UID:mpe-").Append(item.Id).Append('-').Append(start.ToUnixTimeSeconds())
                .Append("@adbphoneexplorer\r\n");
            sb.Append("DTSTAMP:").Append(DateTimeOffset.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("DTSTART:").Append(start.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("DTEND:").Append(end.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("SUMMARY:").Append(Escape(item.Title)).Append("\r\n");

            if (!string.IsNullOrWhiteSpace(item.Location))
            {
                sb.Append("LOCATION:").Append(Escape(item.Location)).Append("\r\n");
            }

            if (!string.IsNullOrWhiteSpace(item.Description))
            {
                sb.Append("DESCRIPTION:").Append(Escape(item.Description)).Append("\r\n");
            }

            sb.Append("END:VEVENT\r\n");
        }

        sb.Append("END:VCALENDAR\r\n");
        return sb.ToString();
    }

    /// <summary>Parsing .ics: VEVENT with DTSTART/DTEND/SUMMARY/LOCATION/DESCRIPTION is supported.</summary>
    public static List<CalendarEvent> ImportICal(string text)
    {
        var events = new List<CalendarEvent>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return events;
        }

        CalendarEvent? current = null;
        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                current = new CalendarEvent();
                continue;
            }

            if (line.StartsWith("END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                if (current is not null)
                {
                    events.Add(current);
                }

                current = null;
                continue;
            }

            if (current is null)
            {
                continue;
            }

            var separator = line.IndexOf(':');
            if (separator <= 0)
            {
                continue;
            }

            var key = line[..separator].ToUpperInvariant();
            var value = line[(separator + 1)..];

            switch (key)
            {
                case "SUMMARY":
                    current.Title = Unescape(value);
                    break;
                case "LOCATION":
                    current.Location = Unescape(value);
                    break;
                case "DESCRIPTION":
                    current.Description = Unescape(value);
                    break;
                case "DTSTART":
                    current.StartMillis = ParseDate(value);
                    break;
                case "DTEND":
                    current.EndMillis = ParseDate(value);
                    break;
            }
        }

        return events;
    }

    /// <summary>Writes events to the phone via <c>content insert</c>.</summary>
    public async Task<int> RestoreAsync(
        IEnumerable<CalendarEvent> events,
        long calendarId,
        IProgress<ProgressReport>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var list = events.ToList();
        var done = 0;

        foreach (var item in list)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var start = item.StartMillis > 0 ? item.StartMillis : DateTimeOffset.Now.ToUnixTimeMilliseconds();
            var end = item.EndMillis > 0 ? item.EndMillis : start + 3_600_000;

            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["calendar_id"] = ContentValue.Int(calendarId),
                ["title"] = ContentValue.Str(item.Title ?? string.Empty),
                ["description"] = ContentValue.Str(item.Description ?? string.Empty),
                ["eventLocation"] = ContentValue.Str(item.Location ?? string.Empty),
                ["dtstart"] = ContentValue.Long(start),
                ["dtend"] = ContentValue.Long(end),
                ["allDay"] = ContentValue.Int(item.AllDay ? 1 : 0),
                ["eventTimezone"] = ContentValue.Str(item.TimeZone ?? TimeZoneInfo.Local.Id),
                ["hasAlarm"] = ContentValue.Int(0)
            };

            var result = await RunAsync(
                ContentCommandBuilder.Insert("content://com.android.calendar/events", values),
                cancellationToken).ConfigureAwait(false);
            result.ThrowIfFailed();

            done++;
            progress?.Report(new ProgressReport(
                Loc.T("Восстановление событий: {0} из {1}", done, list.Count),
                100.0 * done / Math.Max(1, list.Count)));
        }

        return done;
    }

    private static string Escape(string? value) => (value ?? string.Empty)
        .Replace("\\", "\\\\")
        .Replace(";", "\\;")
        .Replace(",", "\\,")
        .Replace("\r\n", "\\n")
        .Replace("\n", "\\n");

    private static string Unescape(string value) => value
        .Replace("\\n", "\n")
        .Replace("\\N", "\n")
        .Replace("\\,", ",")
        .Replace("\\;", ";")
        .Replace("\\\\", "\\");

    private static long ParseDate(string value)
    {
        var text = value.Trim();
        if (text.EndsWith('Z'))
        {
            text = text[..^1];
        }

        var formats = new[] { "yyyyMMdd'T'HHmmss", "yyyyMMdd" };
        foreach (var format in formats)
        {
            if (DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            {
                return new DateTimeOffset(parsed, TimeSpan.Zero).ToUnixTimeMilliseconds();
            }
        }

        return 0;
    }
}
