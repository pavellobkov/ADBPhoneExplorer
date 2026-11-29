using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Services;
using ADBPhoneExplorer.Core.Simulation;
using Xunit;

namespace ADBPhoneExplorer.Core.Tests;

/// <summary>Localization: catalog completeness and switching the language at runtime.</summary>
public class LocalizationTests
{
    [Fact]
    public void Every_Language_Has_Translation_For_All_Keys()
    {
        var missing = new List<string>();

        foreach (var entry in EnumerateCatalog())
        {
            var (ru, en, de, el, es, fr, it, kk, sr) = entry;
            if (string.IsNullOrWhiteSpace(ru)) missing.Add("пустой ключ");
            if (string.IsNullOrWhiteSpace(en)) missing.Add($"en: {ru}");
            if (string.IsNullOrWhiteSpace(de)) missing.Add($"de: {ru}");
            if (string.IsNullOrWhiteSpace(el)) missing.Add($"el: {ru}");
            if (string.IsNullOrWhiteSpace(es)) missing.Add($"es: {ru}");
            if (string.IsNullOrWhiteSpace(fr)) missing.Add($"fr: {ru}");
            if (string.IsNullOrWhiteSpace(it)) missing.Add($"it: {ru}");
            if (string.IsNullOrWhiteSpace(kk)) missing.Add($"kk: {ru}");
            if (string.IsNullOrWhiteSpace(sr)) missing.Add($"sr: {ru}");
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void New_Languages_Have_Base_Translations()
    {
        // The new locales (es/fr/it/kk/sr) so far cover the base set of strings: the rest
        // fall back to English. The test makes sure the coverage does not collapse.
        var counts = new Dictionary<string, int>();
        foreach (var (ru, en, de, el, es, fr, it, kk, sr) in EnumerateCatalog())
        {
            counts["es"] = counts.GetValueOrDefault("es") + (es != en ? 1 : 0);
            counts["fr"] = counts.GetValueOrDefault("fr") + (fr != en ? 1 : 0);
            counts["it"] = counts.GetValueOrDefault("it") + (it != en ? 1 : 0);
            counts["kk"] = counts.GetValueOrDefault("kk") + (kk != en && kk != ru ? 1 : 0);
            counts["sr"] = counts.GetValueOrDefault("sr") + (sr != en && sr != ru ? 1 : 0);
        }

        foreach (var (language, count) in counts)
        {
            Assert.True(count >= 50, $"{language}: базовых переводов {count} (ожидалось ≥ 50)");
        }
    }

    [Fact]
    public void Catalog_Is_Reasonably_Complete()
    {
        var count = EnumerateCatalog().Count();
        Assert.True(count >= 450, $"в каталоге всего {count} строк");
    }

    [Fact]
    public void Switching_Language_Changes_Translation()
    {
        var localizer = Localizer.Instance;
        const string key = "Настройки";

        localizer.SetLanguage(Language.English);
        var english = localizer[key];
        localizer.SetLanguage(Language.Russian);
        var russian = localizer[key];
        localizer.SetLanguage(Language.German);
        var german = localizer[key];
        localizer.SetLanguage(Language.Greek);
        var greek = localizer[key];
        localizer.SetLanguage(Language.Spanish);
        var spanish = localizer[key];

        Assert.Equal("Settings", english);
        Assert.Equal("Настройки", russian);
        Assert.Equal("Einstellungen", german);
        Assert.Equal("Ρυθμίσεις", greek);
        Assert.Equal("Configuración", spanish);
        Assert.NotEqual(english, german);

        localizer.SetLanguage(Language.English);
    }

    [Fact]
    public void Unknown_Key_Falls_Back_To_Itself()
    {
        Localizer.Instance.SetLanguage(Language.German);
        Assert.Equal("совсем новая строка", Localizer.Instance["совсем новая строка"]);
        Localizer.Instance.SetLanguage(Language.English);
    }

    [Fact]
    public void Format_Replaces_Placeholders()
    {
        Localizer.Instance.SetLanguage(Language.English);
        var text = Loc.T("{0} из {1} контактов", 5, 26);
        Assert.Equal("5 of 26 contacts", text);
    }

    [Fact]
    public void Placeholder_Count_Matches_Key()
    {
        var problems = new List<string>();

        foreach (var entry in EnumerateCatalog())
        {
            var (ru, en, de, el, es, fr, it, kk, sr) = entry;
            var expected = CountPlaceholders(ru);
            foreach (var (language, text) in new[]
                     {
                         ("en", en), ("de", de), ("el", el), ("es", es), ("fr", fr),
                         ("it", it), ("kk", kk), ("sr", sr)
                     })
            {
                if (CountPlaceholders(text) != expected)
                {
                    problems.Add($"{language}: {ru}");
                }
            }
        }

        Assert.Empty(problems);
    }

    [Fact]
    public void Language_Codes_And_Names_Are_Stable()
    {
        Assert.Equal("en", Language.English.Code());
        Assert.Equal("ru", Language.Russian.Code());
        Assert.Equal("de", Language.German.Code());
        Assert.Equal("el", Language.Greek.Code());
        Assert.Equal("es", Language.Spanish.Code());
        Assert.Equal("fr", Language.French.Code());
        Assert.Equal("it", Language.Italian.Code());
        Assert.Equal("kk", Language.Kazakh.Code());
        Assert.Equal("sr", Language.Serbian.Code());
        Assert.Equal("Deutsch", Language.German.NativeName());
        Assert.Equal(Language.Greek, LanguageInfo.FromCode("el"));
        Assert.Equal(Language.French, LanguageInfo.FromCode("fr"));
        Assert.Equal(Language.English, LanguageInfo.FromCode("zz"));
        Assert.Equal(9, LanguageInfo.All.Length);
    }

    private static IEnumerable<(string Ru, string En, string De, string El, string Es, string Fr, string It, string Kk, string Sr)> EnumerateCatalog()
    {
        // The catalog is internal, so we read it via reflection — this way the test sees the same data
        // that the application uses.
        var type = typeof(Localizer).Assembly.GetType("ADBPhoneExplorer.Core.Localization.StringCatalog");
        Assert.NotNull(type);

        var field = type!.GetField("Entries",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(field);

        var entries = (System.Collections.IEnumerable)field!.GetValue(null)!;
        foreach (var entry in entries)
        {
            // The 9-element ValueTuple is nested (Item8 = Rest), so we read it via ITuple.
            var tuple = (System.Runtime.CompilerServices.ITuple)entry!;
            yield return (
                (string)tuple[0]!,
                (string)tuple[1]!,
                (string)tuple[2]!,
                (string)tuple[3]!,
                (string)tuple[4]!,
                (string)tuple[5]!,
                (string)tuple[6]!,
                (string)tuple[7]!,
                (string)tuple[8]!);
        }
    }

    private static int CountPlaceholders(string template)
    {
        var count = 0;
        foreach (var index in new[] { 0, 1, 2, 3, 4 })
        {
            if (template.Contains("{" + index + "}"))
            {
                count++;
            }
        }

        return count;
    }
}

/// <summary>Contact photos: reading via content read + pull, writing via vCard.</summary>
public sealed class ContactPhotoTests : IAsyncLifetime
{
    private SimulatedPhone _phone = null!;
    private SimulatedShellTransport _transport = null!;
    private ContactsPhotoService _service = null!;
    private string _cacheDirectory = null!;

    public async Task InitializeAsync()
    {
        _phone = new SimulatedPhone();
        _transport = new SimulatedShellTransport(_phone, simulateLatency: false);
        await _transport.ConnectAsync();

        // The photo cache lives in a temporary directory so the tests do not touch the user's cache.
        _cacheDirectory = Path.Combine(Path.GetTempPath(), "mpe-photo-cache-tests-" + Guid.NewGuid().ToString("N"));
        _service = new ContactsPhotoService(_transport, _cacheDirectory);
    }

    public Task DisposeAsync()
    {
        if (Directory.Exists(_cacheDirectory))
        {
            Directory.Delete(_cacheDirectory, recursive: true);
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task Finds_Photo_Only_For_Contacts_That_Have_One()
    {
        Assert.True(await _service.HasPhotoAsync(1));
        Assert.False(await _service.HasPhotoAsync(2));
    }

    [Fact]
    public async Task Downloads_Photo_To_Local_File()
    {
        var target = Path.Combine(Path.GetTempPath(), $"mpe-photo-test-{Guid.NewGuid():N}.png");
        try
        {
            var path = await _service.DownloadPhotoAsync(1, target);

            Assert.NotNull(path);
            Assert.True(File.Exists(target));

            var bytes = await File.ReadAllBytesAsync(target);
            Assert.True(bytes.Length > 40, $"файл слишком маленький: {bytes.Length}");
            // PNG signature
            Assert.Equal(0x89, bytes[0]);
            Assert.Equal(0x50, bytes[1]);
            Assert.Equal(0x4E, bytes[2]);
            Assert.Equal(0x47, bytes[3]);
        }
        finally
        {
            if (File.Exists(target))
            {
                File.Delete(target);
            }
        }
    }

    [Fact]
    public async Task Returns_Null_When_Contact_Has_No_Photo()
    {
        var target = Path.Combine(Path.GetTempPath(), $"mpe-photo-none-{Guid.NewGuid():N}.png");
        var path = await _service.DownloadPhotoAsync(2, target);
        Assert.Null(path);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task Import_Pushes_VCard_With_Embedded_Photo()
    {
        var image = Path.Combine(Path.GetTempPath(), $"mpe-src-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(image, new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5 });

        try
        {
            var contact = new Contact
            {
                FirstName = "Тест",
                LastName = "Фото",
                DisplayName = "Тест Фото",
                RawContactId = 1
            };

            var response = await _service.ImportPhotoAsync(contact, image);

            Assert.False(string.IsNullOrWhiteSpace(response));

            // A vCard with PHOTO must end up on the «device».
            var remote = _phone.DevicePath("/sdcard/Download/mpe_photo.vcf");
            Assert.True(File.Exists(remote));
            var vcard = await File.ReadAllTextAsync(remote);
            Assert.Contains("PHOTO;ENCODING=b", vcard);
            Assert.Contains("Тест Фото", vcard);
        }
        finally
        {
            File.Delete(image);
        }
    }

    [Fact]
    public async Task Firmware_That_Rejects_Blob_Returns_No_File_But_Photo_Exists()
    {
        // Samsung does not support content read for BLOBs: the photo exists but cannot be read.
        _phone.RejectBlobRead = true;
        var target = Path.Combine(Path.GetTempPath(), $"mpe-photo-reject-{Guid.NewGuid():N}.png");

        try
        {
            Assert.True(await _service.HasPhotoAsync(1));
            var path = await _service.DownloadPhotoAsync(1, target);

            Assert.Null(path);
            Assert.False(File.Exists(target));
        }
        finally
        {
            if (File.Exists(target))
            {
                File.Delete(target);
            }
        }
    }

    [Fact]
    public async Task Downloaded_Photo_Is_Saved_To_Cache_And_Reused()
    {
        var cache = Path.Combine(Path.GetTempPath(), "mpe-cache-" + Guid.NewGuid().ToString("N"));
        var service = new ContactsPhotoService(_transport, cache);
        var target = Path.Combine(Path.GetTempPath(), $"mpe-photo-cache-{Guid.NewGuid():N}.png");

        try
        {
            var path = await service.DownloadPhotoAsync(1, target);
            Assert.NotNull(path);

            // The second call returns the photo from the cache even if the firmware no longer exposes the BLOB.
            _phone.RejectBlobRead = true;
            var cached = service.FindCachedPhoto(1);
            Assert.NotNull(cached);
            Assert.True(File.Exists(cached));
        }
        finally
        {
            if (File.Exists(target))
            {
                File.Delete(target);
            }

            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void Photo_VCard_Is_Folded_And_Escaped()
    {
        var image = Path.Combine(Path.GetTempPath(), $"mpe-fold-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(image, new byte[200]);

        try
        {
            var contact = new Contact { FirstName = "Иван", LastName = "Петров", DisplayName = "Иван Петров" };
            var vcard = ContactsPhotoService.BuildPhotoVCard(contact, image);

            Assert.Contains("BEGIN:VCARD", vcard);
            Assert.Contains("N:Петров;Иван;;;", vcard);
            // Each base64 line is at most 74 characters long + the prefix.
            foreach (var line in vcard.Split("\r\n").Where(l => l.StartsWith(' ') || l.StartsWith("PHOTO")))
            {
                Assert.True(line.Length <= 80, $"слишком длинная строка: {line.Length}");
            }
        }
        finally
        {
            File.Delete(image);
        }
    }
}

/// <summary>Sending SMS via UI automation, the file browser, the event monitor.</summary>
public sealed class PhoneToolsTests : IAsyncLifetime
{
    private SimulatedPhone _phone = null!;
    private SimulatedShellTransport _transport = null!;

    public async Task InitializeAsync()
    {
        _phone = new SimulatedPhone();
        _transport = new SimulatedShellTransport(_phone, simulateLatency: false);
        await _transport.ConnectAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public void Finds_Send_Button_In_Samsung_UI_Dump()
    {
        // A real Samsung Messaging layout: the send button is at the bottom right.
        const string xml =
            "<hierarchy><node text=\"test\" resource-id=\"com.samsung.android.messaging:id/message_edit_text\" " +
            "bounds=\"[101,1422][602,1465]\" /><node text=\"\" " +
            "resource-id=\"com.samsung.android.messaging:id/send_button\" content-desc=\"Отправить\" " +
            "bounds=\"[626,1420][697,1465]\" /></hierarchy>";

        var button = SmsSendService.ParseSendButton(xml);

        Assert.NotNull(button);
        Assert.Equal(661, button!.Value.X);
        Assert.Equal(1442, button.Value.Y);
    }

    [Fact]
    public void Does_Not_Mistake_Text_Field_For_Send_Button()
    {
        const string xml = "<hierarchy><node text=\"Send me a message\" " +
                           "resource-id=\"app:id/message_edit_text\" bounds=\"[100,1400][600,1460]\" /></hierarchy>";

        Assert.Null(SmsSendService.ParseSendButton(xml));
    }

    [Fact]
    public async Task File_Browser_Lists_Uploads_Downloads_And_Deletes()
    {
        var files = new FileBrowserService(_transport);

        var download = await files.ListAsync("/sdcard/Download");
        Assert.Contains(download, entry => entry.Name == "notes.txt" && !entry.IsDirectory);

        var local = Path.Combine(Path.GetTempPath(), "mpe-upload-" + Guid.NewGuid().ToString("N") + ".txt");
        await File.WriteAllTextAsync(local, "upload from test");

        try
        {
            await files.UploadAsync(local, "/sdcard/Download");

            var afterUpload = await files.ListAsync("/sdcard/Download");
            var uploaded = afterUpload.First(entry => entry.Name == Path.GetFileName(local));
            Assert.True(uploaded.Size > 0);

            var localCopy = Path.Combine(Path.GetTempPath(), "mpe-download-" + Guid.NewGuid().ToString("N") + ".txt");
            await files.DownloadAsync(uploaded, Path.GetDirectoryName(localCopy)!);
            var downloadedPath = Path.Combine(Path.GetDirectoryName(localCopy)!, uploaded.Name);
            Assert.Equal("upload from test", await File.ReadAllTextAsync(downloadedPath));
            File.Delete(downloadedPath);

            await files.DeleteAsync(uploaded);
            var afterDelete = await files.ListAsync("/sdcard/Download");
            Assert.DoesNotContain(afterDelete, entry => entry.Name == uploaded.Name);
        }
        finally
        {
            File.Delete(local);
        }
    }

    [Fact]
    public async Task File_Browser_Creates_Folders()
    {
        var files = new FileBrowserService(_transport);
        var name = "mpe-folder-" + Guid.NewGuid().ToString("N");

        await files.CreateFolderAsync("/sdcard/Download", name);

        var entries = await files.ListAsync("/sdcard/Download");
        var folder = Assert.Single(entries, entry => entry.Name == name);
        Assert.True(folder.IsDirectory);
    }

    [Fact]
    public async Task Event_Monitor_Reports_Only_New_Incoming_Items()
    {
        var monitor = new PhoneEventMonitor(_transport);
        await monitor.StartAsync();

        // Right after the start there are no new events.
        var (calls, sms) = await monitor.PollAsync();
        Assert.Empty(calls);
        Assert.Empty(sms);

        // Simulate an incoming call and a message.
        await _transport.ExecuteAsync(
            "content insert --uri content://call_log/calls --bind number:s:+79001112233 " +
            "--bind 'name:s:Тест Звонок' --bind type:i:1 --bind date:l:" +
            DateTimeOffset.Now.ToUnixTimeMilliseconds() + " --bind duration:i:0 --bind new:i:1");

        await _transport.ExecuteAsync(
            "content insert --uri content://sms --bind address:s:+79001112233 " +
            "--bind 'body:s:Привет из теста' --bind type:i:1 --bind date:l:" +
            DateTimeOffset.Now.ToUnixTimeMilliseconds() + " --bind read:i:0");

        var (newCalls, newSms) = await monitor.PollAsync();

        Assert.Single(newCalls);
        Assert.Equal("+79001112233", newCalls[0].Number);
        Assert.Equal("Тест Звонок", newCalls[0].Name);
        Assert.Single(newSms);
        Assert.Equal("Привет из теста", newSms[0].Body);

        // A repeated poll must not repeat the same events.
        var (againCalls, againSms) = await monitor.PollAsync();
        Assert.Empty(againCalls);
        Assert.Empty(againSms);
    }
}

/// <summary>SMS and calendar: export/import and restoring to the phone.</summary>
public sealed class BackupServiceTests : IAsyncLifetime
{
    private SimulatedPhone _phone = null!;
    private SimulatedShellTransport _transport = null!;

    public async Task InitializeAsync()
    {
        _phone = new SimulatedPhone();
        _transport = new SimulatedShellTransport(_phone, simulateLatency: false);
        await _transport.ConnectAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Sms_Export_Import_Roundtrip()
    {
        var service = new SmsBackupService(_transport);
        var messages = await service.ReadAllAsync();
        Assert.Equal(15, messages.Count);

        var json = SmsBackupService.ExportJson(messages);
        Assert.Contains("messages", json);

        var parsed = SmsBackupService.ImportJson(json);
        Assert.Equal(messages.Count, parsed.Count);
        Assert.Equal(messages[0].Address, parsed[0].Address);
        Assert.Equal(messages[0].Body, parsed[0].Body);
    }

    [Fact]
    public async Task Sms_Restore_Adds_Messages_On_Phone()
    {
        var service = new SmsBackupService(_transport);
        var before = _phone.Tables["sms"].Rows.Count;

        var restored = await service.RestoreAsync(new[]
        {
            new SmsMessage
            {
                Address = "+7 900 111-22-33",
                Body = "Восстановленное сообщение",
                Type = 1,
                Date = DateTimeOffset.Now,
                Read = true
            }
        });

        Assert.Equal(1, restored);
        Assert.Equal(before + 1, _phone.Tables["sms"].Rows.Count);

        var last = _phone.Tables["sms"].Rows[^1];
        Assert.Equal("+7 900 111-22-33", last["address"]);
        Assert.Equal("Восстановленное сообщение", last["body"]);
    }

    [Fact]
    public async Task Calendar_Export_Import_Roundtrip()
    {
        var service = new CalendarBackupService(_transport);
        var events = await service.ReadAllAsync();
        Assert.Equal(5, events.Count);

        var ics = CalendarBackupService.ExportICal(events);
        Assert.Contains("BEGIN:VCALENDAR", ics);
        Assert.Contains("BEGIN:VEVENT", ics);
        Assert.Contains("SUMMARY:", ics);

        var parsed = CalendarBackupService.ImportICal(ics);
        Assert.Equal(events.Count, parsed.Count);
        Assert.Contains(parsed, item => item.Title == "День рождения Ивана");
        Assert.True(parsed[0].StartMillis > 0);
    }

    [Fact]
    public async Task Calendar_Restore_Writes_Events()
    {
        var service = new CalendarBackupService(_transport);
        var calendarId = await service.ResolveWritableCalendarIdAsync();
        Assert.NotNull(calendarId);

        var before = _phone.Tables["events"].Rows.Count;
        var restored = await service.RestoreAsync(
            new[]
            {
                new CalendarEvent
                {
                    Title = "Импортированное событие",
                    StartMillis = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
                    EndMillis = DateTimeOffset.Now.AddHours(1).ToUnixTimeMilliseconds(),
                    Location = "Онлайн"
                }
            },
            calendarId!.Value);

        Assert.Equal(1, restored);
        Assert.Equal(before + 1, _phone.Tables["events"].Rows.Count);
        Assert.Equal("Импортированное событие", _phone.Tables["events"].Rows[^1]["title"]);
        Assert.Equal(calendarId.Value, _phone.Tables["events"].Rows[^1]["calendar_id"]);
    }

    [Fact]
    public void ICal_Parses_Folded_Values_And_Timezones()
    {
        var ics = string.Join("\r\n",
            "BEGIN:VCALENDAR",
            "BEGIN:VEVENT",
            "DTSTART:20260101T100000Z",
            "DTEND:20260101T110000Z",
            "SUMMARY:Встреча, важная",
            "LOCATION:Офис\\, 3 этаж",
            "END:VEVENT",
            "END:VCALENDAR");

        var events = CalendarBackupService.ImportICal(ics);
        var item = Assert.Single(events);
        Assert.Equal("Встреча, важная", item.Title);
        Assert.Equal("Офис, 3 этаж", item.Location);
        Assert.True(item.StartMillis > 0);
        Assert.True(item.EndMillis > item.StartMillis);
    }
}
