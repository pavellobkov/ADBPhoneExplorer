using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Services;
using ADBPhoneExplorer.Core.Simulation;
using Xunit;

namespace ADBPhoneExplorer.Core.Tests;

/// <summary>
/// Integration tests: the real <see cref="ContactsService"/> works through a transport
/// that emulates <c>adb shell content ...</c>. This way the whole chain is checked:
/// «model → shell command → parsing of the provider response → model».
/// </summary>
public sealed class ContactsServiceTests : IAsyncLifetime
{
    private SimulatedPhone _phone = null!;
    private SimulatedShellTransport _transport = null!;
    private ContactsService _service = null!;

    public async Task InitializeAsync()
    {
        _phone = new SimulatedPhone();
        _transport = new SimulatedShellTransport(_phone, simulateLatency: false);
        await _transport.ConnectAsync();
        _service = new ContactsService(_transport);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Reads_Seeded_Contacts()
    {
        var contacts = await _service.GetContactsAsync();

        Assert.True(contacts.Count >= 20, $"ожидалось не меньше 20 контактов, получено {contacts.Count}");

        var ivan = contacts.First(c => c.EffectiveDisplayName.Contains("Петров"));
        Assert.Equal("Иван", ivan.FirstName);
        Assert.Equal("Петров", ivan.LastName);
        Assert.Contains(ivan.Phones, p => p.Number == "+7 916 123-45-67");
        Assert.Contains(ivan.Emails, e => e.Address == "i.petrov@example.ru");
        Assert.Equal("1985-04-12", ivan.Birthday);
        Assert.Equal("Друг детства", ivan.Note);
        Assert.Equal("ООО «Ромашка»", ivan.Organization);
        Assert.NotNull(ivan.Addresses.FirstOrDefault()?.City);
        Assert.True(ivan.RawContactId > 0);
    }

    [Fact]
    public async Task By_Default_Loads_Only_Phone_Book_Contacts()
    {
        var contacts = await _service.GetContactsAsync();

        Assert.DoesNotContain(contacts, c => c.AccountType == "org.telegram.messenger");
        Assert.DoesNotContain(contacts, c => c.AccountType == "com.viber.voip");
        Assert.All(contacts, c => Assert.False(c.IsAppContact));
    }

    [Fact]
    public async Task App_Contacts_Load_Only_When_Requested()
    {
        var withApps = await _service.GetContactsAsync(includeAppContacts: true);

        Assert.Contains(withApps, c => c.AccountType == "org.telegram.messenger");
        Assert.Contains(withApps, c => c.AccountType == "com.viber.voip");
        Assert.Contains(withApps, c => c.IsAppContact);
        Assert.Contains(withApps, c => c.SourceDisplay == "Telegram");
        Assert.Contains(withApps, c => c.SourceDisplay == "Viber");
    }

    [Fact]
    public async Task Phone_Book_Contacts_Are_Not_App_Contacts()
    {
        var contacts = await _service.GetContactsAsync();
        var local = contacts.First(c => c.EffectiveDisplayName.Contains("Петров"));

        Assert.False(local.IsAppContact);
        Assert.Equal(ADBPhoneExplorer.Core.Localization.Loc.T("Локальные (телефон)"), local.SourceDisplay);
    }

    [Fact]
    public async Task Reads_Groups()
    {
        var groups = await _service.GetGroupsAsync();

        Assert.Equal(4, groups.Count);
        Assert.Contains(groups, g => g.Title == "Работа");
        Assert.Contains(groups, g => g.Title == "Семья");
    }

    [Fact]
    public async Task Resolves_Local_Account_By_Default()
    {
        var account = await _service.ResolveDefaultAccountAsync();

        Assert.True(account.IsLocal);
        Assert.Null(account.Type);
    }

    [Fact]
    public async Task Creates_Contact_With_Phone_Email_And_Note()
    {
        var contact = new Contact
        {
            FirstName = "Тест",
            LastName = "Контакт",
            DisplayName = "Тест Контакт",
            Note = "Создан автотестом",
            Birthday = "2000-01-02",
            Phones =
            {
                new PhoneEntry { Number = "+7 900 000-00-01", Type = ContactsContract.PhoneType.Mobile },
                new PhoneEntry { Number = "+7 495 000-00-02", Type = ContactsContract.PhoneType.Work }
            },
            Emails = { new EmailEntry { Address = "test@example.com", Type = ContactsContract.EmailType.Work } },
            Addresses =
            {
                new PostalEntry
                {
                    Type = ContactsContract.AddressType.Home,
                    Street = "ул. Тестовая, 1",
                    City = "Москва",
                    PostCode = "101000",
                    Country = "Россия"
                }
            }
        };

        var rawId = await _service.CreateContactAsync(contact);

        Assert.True(rawId > 0);

        // Check that the rows have really appeared in the provider.
        var rawRow = _phone.Tables["raw_contacts"].Rows.Single(r => (long)r["_id"]! == rawId);
        Assert.Equal("Тест Контакт", rawRow["display_name"]);
        Assert.Null(rawRow["account_type"]);

        var dataRows = _phone.Tables["data"].Rows
            .Where(r => (long)r["raw_contact_id"]! == rawId)
            .ToList();

        Assert.Contains(dataRows, r => (string?)r["mimetype"] == ContactsContract.Mimetype.Name);
        Assert.Equal(2, dataRows.Count(r => (string?)r["mimetype"] == ContactsContract.Mimetype.Phone));
        Assert.Single(dataRows, r => (string?)r["mimetype"] == ContactsContract.Mimetype.Email);
        Assert.Single(dataRows, r => (string?)r["mimetype"] == ContactsContract.Mimetype.Note);
        Assert.Single(dataRows, r => (string?)r["mimetype"] == ContactsContract.Mimetype.Event);

        var phoneRow = dataRows.First(r => (string?)r["mimetype"] == ContactsContract.Mimetype.Phone);
        Assert.Equal("+7 900 000-00-01", phoneRow["data1"]);
        Assert.Equal("+79000000001", phoneRow["data4"]);
        Assert.Equal((long)ContactsContract.PhoneType.Mobile, phoneRow["data2"]);

        // The contact is visible in the common list.
        var contacts = await _service.GetContactsAsync();
        var created = contacts.Single(c => c.RawContactId == rawId);
        Assert.Equal("Тест Контакт", created.EffectiveDisplayName);
        Assert.Equal(2, created.Phones.Count);
        Assert.Equal("test@example.com", created.Emails[0].Address);
    }

    [Fact]
    public async Task Update_Changes_DisplayName_And_Phone()
    {
        var contacts = await _service.GetContactsAsync();
        var contact = contacts.First(c => c.EffectiveDisplayName.Contains("Морозова")).Clone();
        var original = contact.Clone();
        var oldPhone = contact.Phones[0];

        contact.FirstName = "Анна-Мария";
        contact.LastName = "Морозова-Смирнова";
        contact.DisplayName = "Анна-Мария Морозова-Смирнова";
        contact.Phones[0].Number = "+7 999 777-66-55";

        await _service.UpdateContactAsync(contact, original);

        var refreshed = await _service.GetContactAsync(contact.RawContactId);
        Assert.NotNull(refreshed);
        Assert.Equal("Анна-Мария", refreshed!.FirstName);
        Assert.Equal("Анна-Мария Морозова-Смирнова", refreshed.DisplayName);
        Assert.Equal("+7 999 777-66-55", refreshed.Phones[0].Number);
        Assert.Equal(oldPhone.DataId, refreshed.Phones[0].DataId); // the same data row — an UPDATE, not an INSERT

        var rawRow = _phone.Tables["raw_contacts"].Rows.Single(r => (long)r["_id"]! == contact.RawContactId);
        Assert.Equal("Анна-Мария Морозова-Смирнова", rawRow["display_name"]);
    }

    [Fact]
    public async Task Update_Adds_Second_Phone_Without_Losing_First()
    {
        var contacts = await _service.GetContactsAsync();
        var contact = contacts.First(c => c.EffectiveDisplayName.Contains("Сидорова")).Clone();
        var original = contact.Clone();
        Assert.Single(contact.Phones);

        contact.Phones.Add(new PhoneEntry
        {
            Number = "+7 495 111-22-33",
            Type = ContactsContract.PhoneType.Work
        });

        await _service.UpdateContactAsync(contact, original);

        var refreshed = await _service.GetContactAsync(contact.RawContactId);
        Assert.NotNull(refreshed);
        Assert.Equal(2, refreshed!.Phones.Count);
        Assert.Contains(refreshed.Phones, p => p.Number == "+7 903 987-65-43");
        Assert.Contains(refreshed.Phones, p => p.Number == "+7 495 111-22-33");
    }

    [Fact]
    public async Task Update_Removes_Phone_That_Was_Deleted_In_Editor()
    {
        var contacts = await _service.GetContactsAsync();
        var contact = contacts.First(c => c.EffectiveDisplayName.Contains("Кузнецов")).Clone();
        var original = contact.Clone();
        Assert.Equal(2, contact.Phones.Count);

        contact.Phones.RemoveAt(1);
        await _service.UpdateContactAsync(contact, original);

        var refreshed = await _service.GetContactAsync(contact.RawContactId);
        Assert.NotNull(refreshed);
        Assert.Single(refreshed!.Phones);
    }

    [Fact]
    public async Task Delete_Removes_Contact_With_All_Data_Rows()
    {
        var contacts = await _service.GetContactsAsync();
        var contact = contacts.First(c => c.EffectiveDisplayName.Contains("Лебедев"));
        var rawId = contact.RawContactId;

        Assert.Contains(_phone.Tables["data"].Rows, r => (long)r["raw_contact_id"]! == rawId);

        await _service.DeleteContactAsync(rawId);

        Assert.DoesNotContain(_phone.Tables["raw_contacts"].Rows, r => (long)r["_id"]! == rawId);
        Assert.DoesNotContain(_phone.Tables["data"].Rows, r => (long)r["raw_contact_id"]! == rawId);

        var afterDelete = await _service.GetContactsAsync();
        Assert.DoesNotContain(afterDelete, c => c.RawContactId == rawId);
    }

    [Fact]
    public async Task Saving_Unchanged_Contact_Sends_No_Write_Commands()
    {
        var contacts = await _service.GetContactsAsync();
        var contact = contacts.First(c => c.EffectiveDisplayName.Contains("Петров")).Clone();

        var commands = new List<string>();
        _service.CommandExecuted += (_, command) => commands.Add(command);

        await _service.UpdateContactAsync(contact, contact.Clone());

        Assert.DoesNotContain(commands, command => command.Contains("content update") || command.Contains("content insert"));
    }

    [Fact]
    public async Task Saving_One_Changed_Field_Sends_Minimal_Commands()
    {
        var contacts = await _service.GetContactsAsync();
        var contact = contacts.First(c => c.EffectiveDisplayName.Contains("Петров")).Clone();
        var original = contact.Clone();
        contact.Note = "новая заметка для проверки";

        var commands = new List<string>();
        _service.CommandExecuted += (_, command) => commands.Add(command);

        await _service.UpdateContactAsync(contact, original);

        var writes = commands.Where(command => command.Contains("content update") || command.Contains("content insert")).ToList();
        Assert.Single(writes);
        Assert.Contains("новая заметка для проверки", writes[0]);

        var refreshed = await _service.GetContactAsync(contact.RawContactId);
        Assert.Equal("новая заметка для проверки", refreshed?.Note);
    }

    [Fact]
    public async Task Starred_Flag_Is_Saved()
    {
        var contacts = await _service.GetContactsAsync();
        var contact = contacts.First().Clone();
        var original = contact.Clone();
        contact.Starred = !contact.Starred;

        await _service.UpdateContactAsync(contact, original);

        var rawRow = _phone.Tables["raw_contacts"].Rows.Single(r => (long)r["_id"]! == contact.RawContactId);
        Assert.Equal(contact.Starred ? 1L : 0L, rawRow["starred"]);
    }

    [Fact]
    public async Task Created_Contact_Can_Be_Deleted_Again()
    {
        var contact = new Contact
        {
            FirstName = "Временный",
            LastName = "Контакт",
            DisplayName = "Временный Контакт",
            Phones = { new PhoneEntry { Number = "+7 900 111-22-33" } }
        };

        var id = await _service.CreateContactAsync(contact);
        var loaded = await _service.GetContactAsync(id);
        Assert.NotNull(loaded);

        await _service.DeleteContactAsync(id);
        Assert.Null(await _service.GetContactAsync(id));
    }

    [Fact]
    public async Task Commands_Are_Logged_As_Adb_Shell_Lines()
    {
        var log = new List<string>();
        _service.CommandExecuted += (_, command) => log.Add(command);

        await _service.GetContactsAsync();

        Assert.NotEmpty(log);
        Assert.Contains(log, c => c.StartsWith("content query --uri content://com.android.contacts/raw_contacts", StringComparison.Ordinal));
        Assert.Contains(log, c => c.Contains("content://com.android.contacts/data"));
    }
}

public sealed class OtherProvidersTests : IAsyncLifetime
{
    private SimulatedShellTransport _transport = null!;
    private ADBPhoneExplorer.Core.Localization.Language _previousLanguage;

    public async Task InitializeAsync()
    {
        // Call direction names come from the localization catalog.
        _previousLanguage = ADBPhoneExplorer.Core.Localization.Localizer.Instance.Language;
        ADBPhoneExplorer.Core.Localization.Localizer.Instance
            .SetLanguage(ADBPhoneExplorer.Core.Localization.Language.Russian);

        _transport = new SimulatedShellTransport(new SimulatedPhone(), simulateLatency: false);
        await _transport.ConnectAsync();
    }

    public Task DisposeAsync()
    {
        ADBPhoneExplorer.Core.Localization.Localizer.Instance.SetLanguage(_previousLanguage);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Call_Log_Is_Read()
    {
        var service = new CallLogService(_transport);
        var calls = await service.GetCallsAsync();

        Assert.Equal(20, calls.Count);
        Assert.Equal("Иван Петров", calls[0].ContactDisplay);
        Assert.Equal("Входящий", calls[0].DirectionText);
        Assert.True(calls[0].Date.HasValue);
        // sorted by date DESC: the first record is the freshest one
        Assert.True(calls[0].Date > calls[1].Date);
    }

    [Fact]
    public async Task Messages_Are_Read()
    {
        var service = new MessagesService(_transport);
        var messages = await service.GetMessagesAsync();

        Assert.Equal(15, messages.Count);
        Assert.Contains(messages, m => m.Body!.Contains("Встречаемся"));
        Assert.All(messages, m => Assert.True(m.Id > 0));
    }

    [Fact]
    public async Task Bookmarks_Are_Read()
    {
        var service = new BookmarksService(_transport);
        var bookmarks = await service.GetBookmarksAsync();

        Assert.Equal(7, bookmarks.Count);
        Assert.Contains(bookmarks, b => b.Url == "https://avaloniaui.net");
    }

    [Fact]
    public async Task Calendar_Events_Are_Read()
    {
        var service = new OrganizerService(_transport);
        var events = await service.GetEventsAsync();

        Assert.Equal(5, events.Count);
        Assert.Contains(events, e => e.Title == "День рождения Ивана");
        Assert.True(events.All(e => e.Start.HasValue));
    }

    [Fact]
    public async Task Device_Info_Is_Read_From_Getprop_And_Dumpsys()
    {
        var service = new DeviceInfoService(_transport);
        var info = await service.GetDeviceInfoAsync();

        Assert.Equal("Pixel 8", info.Model);
        Assert.Equal("Google", info.Manufacturer);
        Assert.Equal("14", info.AndroidVersion);
        Assert.Equal("34", info.ApiLevel);
        Assert.Equal(86, info.BatteryLevel);
        Assert.Equal("Заряжается", info.BatteryStatus);
        Assert.Equal("29.1 °C", info.BatteryTemperature);
        Assert.Equal("1080×2400 px", info.ScreenResolution);
        Assert.Contains("Pixel 8", info.DisplayName);
    }

    [Fact]
    public async Task Diagnostics_Report_Success()
    {
        var service = new DeviceInfoService(_transport);
        var checks = await service.RunDiagnosticsAsync();

        Assert.NotEmpty(checks);
        Assert.All(checks, check => Assert.True(check.Passed, $"{check.Name}: {check.Details}"));
    }
}
