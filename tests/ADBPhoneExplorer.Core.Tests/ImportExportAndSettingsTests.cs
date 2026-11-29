using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.ImportExport;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Services;
using ADBPhoneExplorer.Core.Settings;
using ADBPhoneExplorer.Core.Simulation;
using Xunit;

namespace ADBPhoneExplorer.Core.Tests;

public class VCardTests
{
    private static Contact SampleContact() => new()
    {
        FirstName = "Иван",
        LastName = "Петров",
        DisplayName = "Иван Петров",
        Nickname = "Ваня",
        Note = "Первая строка\nвторая строка",
        Organization = "ООО «Ромашка»",
        Department = "Продажи",
        JobTitle = "Директор",
        Website = "https://example.ru",
        Birthday = "1985-04-12",
        Phones =
        {
            new PhoneEntry { Number = "+7 916 123-45-67", Type = ContactsContract.PhoneType.Mobile },
            new PhoneEntry { Number = "+7 495 123-45-67", Type = ContactsContract.PhoneType.Work }
        },
        Emails =
        {
            new EmailEntry { Address = "i.petrov@example.ru", Type = ContactsContract.EmailType.Work }
        },
        Addresses =
        {
            new PostalEntry
            {
                Type = ContactsContract.AddressType.Home,
                Street = "ул. Ленина, 12",
                City = "Москва",
                PostCode = "101000",
                Country = "Россия"
            }
        }
    };

    [Fact]
    public void Exports_Valid_VCard3()
    {
        var text = VCardWriter.WriteSingle(SampleContact());

        Assert.StartsWith("BEGIN:VCARD\r\n", text);
        Assert.Contains("VERSION:3.0", text);
        Assert.Contains("FN:Иван Петров", text);
        Assert.Contains("N:Петров;Иван;;;", text);
        Assert.Contains("TEL;TYPE=CELL:+7 916 123-45-67", text);
        Assert.Contains("EMAIL;TYPE=WORK:i.petrov@example.ru", text);
        Assert.Contains("ORG:ООО «Ромашка»;Продажи", text);
        Assert.Contains("BDAY:1985-04-12", text);
        Assert.Contains("NOTE:Первая строка\\nвторая строка", text);
        Assert.EndsWith("END:VCARD\r\n", text);
    }

    [Fact]
    public void Escapes_Special_Characters()
    {
        var contact = new Contact { FirstName = "Smith", LastName = "Doe; Jr.", Note = "a, b\\c" };
        var text = VCardWriter.WriteSingle(contact);

        Assert.Contains("N:Doe\\; Jr.;Smith;;;", text);
        Assert.Contains("NOTE:a\\, b\\\\c", text);
    }

    [Fact]
    public void Roundtrip_Preserves_Fields()
    {
        var original = SampleContact();
        var text = VCardWriter.WriteSingle(original);

        var parsed = Assert.Single(VCardReader.Read(text));

        Assert.Equal("Иван", parsed.FirstName);
        Assert.Equal("Петров", parsed.LastName);
        Assert.Equal("Ваня", parsed.Nickname);
        Assert.Equal("Первая строка\nвторая строка", parsed.Note);
        Assert.Equal("ООО «Ромашка»", parsed.Organization);
        Assert.Equal("Директор", parsed.JobTitle);
        Assert.Equal("1985-04-12", parsed.Birthday);
        Assert.Equal(2, parsed.Phones.Count);
        Assert.Contains(parsed.Phones, p => p.Number == "+7 916 123-45-67" && p.Type == ContactsContract.PhoneType.Mobile);
        Assert.Contains(parsed.Phones, p => p.Number == "+7 495 123-45-67" && p.Type == ContactsContract.PhoneType.Work);
        Assert.Equal("i.petrov@example.ru", parsed.Emails[0].Address);
        Assert.Equal("Москва", parsed.Addresses[0].City);
    }

    [Fact]
    public void Parses_Multiple_Cards_And_Folded_Lines()
    {
        var text = string.Join("\r\n",
            "BEGIN:VCARD", "VERSION:3.0", "FN:Иван Петров", "N:Петров;Иван;;;", "END:VCARD",
            "BEGIN:VCARD", "VERSION:3.0", "FN:Мария", "NOTE:длинная строка",
            "  продолжение строки", "END:VCARD");

        var contacts = VCardReader.Read(text);

        Assert.Equal(2, contacts.Count);
        Assert.Equal("Иван Петров", contacts[0].DisplayName);
        Assert.Equal("Мария", contacts[1].DisplayName);
        Assert.Equal("длинная строка продолжение строки", contacts[1].Note);
    }

    [Fact]
    public void Parses_VCard21_Without_Fn()
    {
        var text = string.Join("\r\n",
            "BEGIN:VCARD", "VERSION:2.1", "N:Сидорова;Мария;;;", "TEL;CELL:9039876543", "END:VCARD");

        var contact = Assert.Single(VCardReader.Read(text));

        Assert.Equal("Мария Сидорова", contact.DisplayName);
        Assert.Equal("9039876543", contact.Phones[0].Number);
    }
}

public class CsvTests
{
    [Fact]
    public void Roundtrip_Preserves_Contacts()
    {
        var contacts = new List<Contact>
        {
            new()
            {
                FirstName = "Иван",
                LastName = "Петров",
                DisplayName = "Иван Петров",
                Organization = "ООО «Ромашка»",
                Note = "Заметка с ; точкой с запятой",
                Birthday = "1985-04-12",
                Phones =
                {
                    new PhoneEntry { Number = "+7 916 123-45-67", Type = ContactsContract.PhoneType.Mobile },
                    new PhoneEntry { Number = "+7 495 123-45-67", Type = ContactsContract.PhoneType.Work }
                },
                Emails = { new EmailEntry { Address = "i.petrov@example.ru" } }
            }
        };

        var csv = CsvContacts.Write(contacts);
        var parsed = CsvContacts.Read(csv);

        var contact = Assert.Single(parsed);
        Assert.Equal("Иван Петров", contact.DisplayName);
        Assert.Equal("ООО «Ромашка»", contact.Organization);
        Assert.Equal("Заметка с ; точкой с запятой", contact.Note);
        Assert.Equal("1985-04-12", contact.Birthday);
        Assert.Contains(contact.Phones, p => p.Number == "+7 916 123-45-67");
        Assert.Contains(contact.Phones, p => p.Number == "+7 495 123-45-67");
        Assert.Equal("i.petrov@example.ru", contact.Emails[0].Address);
    }

    [Fact]
    public void Header_Is_Written()
    {
        var csv = CsvContacts.Write(Array.Empty<Contact>());
        Assert.Contains("Name;First name;Last name", csv);
    }
}

public class SettingsStoreTests
{
    [Fact]
    public void Saves_And_Loads_Settings()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mpe-tests-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "settings.json");

        try
        {
            var store = new SettingsStore(path);
            var settings = new AppSettings();
            settings.Connection.Mode = ConnectionMode.Wifi;
            settings.Connection.WifiHost = "10.0.0.5";
            settings.Appearance.SkinId = "nord";
            settings.Appearance.Flavour = ThemeFlavour.Dark;
            settings.Behaviour.ConfirmDelete = false;

            store.Save(settings);

            Assert.True(File.Exists(path));

            var loaded = new SettingsStore(path).Load();
            Assert.Equal(ConnectionMode.Wifi, loaded.Connection.Mode);
            Assert.Equal("10.0.0.5", loaded.Connection.WifiHost);
            Assert.Equal("nord", loaded.Appearance.SkinId);
            Assert.Equal(ThemeFlavour.Dark, loaded.Appearance.Flavour);
            Assert.False(loaded.Behaviour.ConfirmDelete);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void Returns_Defaults_When_File_Missing()
    {
        var loaded = new SettingsStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json")).Load();
        Assert.Equal(ConnectionMode.Usb, loaded.Connection.Mode);
        Assert.True(loaded.Connection.AutoConnect);
        Assert.Equal("mint", loaded.Appearance.SkinId);
    }

    [Fact]
    public void Returns_Defaults_When_File_Corrupted()
    {
        var path = Path.Combine(Path.GetTempPath(), "mpe-broken-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, "{ это не json ");
        try
        {
            var loaded = new SettingsStore(path).Load();
            Assert.NotNull(loaded);
            Assert.Equal(ConnectionMode.Usb, loaded.Connection.Mode);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class ContactSyncServiceTests
{
    private readonly ContactSyncService _sync = new();

    [Fact]
    public void Detects_New_Contacts_To_Add_To_Phone()
    {
        var local = new List<Contact>
        {
            new() { FirstName = "Новый", LastName = "Контакт", DisplayName = "Новый Контакт", Phones = { new PhoneEntry { Number = "+7 900 111-22-33" } } }
        };
        var phone = new List<Contact>
        {
            new() { RawContactId = 1, FirstName = "Старый", LastName = "Контакт", DisplayName = "Старый Контакт" }
        };

        var plan = _sync.BuildPlan(local, phone);

        Assert.Single(plan.ToAddToPhone);
        Assert.Empty(plan.ToUpdatePhone);
        Assert.Single(plan.ToAddToLocal);
    }

    [Fact]
    public void Detects_Field_Changes()
    {
        var local = new List<Contact>
        {
            new() { FirstName = "Иван", LastName = "Петров", DisplayName = "Иван Петров", Note = "новая заметка" }
        };
        var phone = new List<Contact>
        {
            new() { RawContactId = 5, FirstName = "Иван", LastName = "Петров", DisplayName = "Иван Петров", Note = "старая заметка" }
        };

        var plan = _sync.BuildPlan(local, phone);

        Assert.Single(plan.ToUpdatePhone);
        Assert.Empty(plan.ToAddToPhone);
        Assert.Empty(plan.ToAddToLocal);
    }

    [Fact]
    public void Keeps_Phone_DataIds_When_Merging()
    {
        var phoneContact = new Contact
        {
            RawContactId = 7,
            FirstName = "Иван",
            LastName = "Петров",
            DisplayName = "Иван Петров",
            Phones = { new PhoneEntry { DataId = 42, Number = "+7 916 123-45-67", Type = ContactsContract.PhoneType.Mobile } }
        };
        var localContact = new Contact
        {
            FirstName = "Иван",
            LastName = "Петров",
            DisplayName = "Иван Петров",
            Note = "добавленная заметка",
            Phones = { new PhoneEntry { Number = "+7 916 123-45-67", Type = ContactsContract.PhoneType.Mobile } }
        };

        var merged = ContactSyncService.MergeIntoPhone(localContact, phoneContact);

        Assert.Equal(7, merged.RawContactId);
        Assert.Equal("добавленная заметка", merged.Note);
        Assert.Equal(42, merged.Phones[0].DataId);
    }
}

public class SimulatorTests
{
    [Fact]
    public async Task Simulator_Supports_Like_And_And_Or_Where_Clauses()
    {
        var phone = new SimulatedPhone();
        var transport = new SimulatedShellTransport(phone, simulateLatency: false);
        await transport.ConnectAsync();

        var result = await transport.ExecuteAsync(
            "content query --uri content://com.android.contacts/data --projection _id:data1 " +
            "--where \"mimetype='vnd.android.cursor.item/phone_v2' AND data2=2\"");

        Assert.True(result.Success);
        Assert.Contains("+7 916 123-45-67", result.Output);
        Assert.DoesNotContain("+7 495 123-45-67", result.Output);
    }

    [Fact]
    public async Task Unknown_Provider_Returns_Error_Like_Android()
    {
        var transport = new SimulatedShellTransport(new SimulatedPhone(), simulateLatency: false);
        await transport.ConnectAsync();

        var result = await transport.ExecuteAsync("content query --uri content://unknown.provider/table");

        Assert.False(result.Success);
        Assert.Contains("Unknown URL", result.Output);
    }

    [Fact]
    public async Task Missing_Raw_Contact_Id_Is_Rejected()
    {
        var transport = new SimulatedShellTransport(new SimulatedPhone(), simulateLatency: false);
        await transport.ConnectAsync();

        var result = await transport.ExecuteAsync(
            "content insert --uri content://com.android.contacts/data --bind mimetype:s:vnd.android.cursor.item/note " +
            "--bind data1:s:test --bind mimetype_id:i:4");

        Assert.False(result.Success);
        Assert.Contains("raw_contact_id", result.Output);
    }

    [Fact]
    public async Task Query_Supports_Sort_And_Projection()
    {
        var transport = new SimulatedShellTransport(new SimulatedPhone(), simulateLatency: false);
        await transport.ConnectAsync();

        var result = await transport.ExecuteAsync(
            "content query --uri content://call_log/calls --projection _id:type --sort 'date DESC'");

        Assert.True(result.Success);
        var rows = Android.ContentQueryParser.Parse(result.Output, new[] { "_id", "type" });
        Assert.Equal(20, rows.Count);
        Assert.Equal(1, rows[0].GetInt("type")); // the freshest call is the incoming one
    }

    [Fact]
    public void Command_Splitter_Handles_Quotes()
    {
        var args = SimulatedPhone.SplitCommand(
            "content query --uri 'content://com.android.contacts/raw_contacts' --where \"a='b c'\"");

        Assert.Equal("content", args[0]);
        Assert.Equal("content://com.android.contacts/raw_contacts", args[3]);
        Assert.Equal("a='b c'", args[5]);
    }

    [Fact]
    public async Task Getprop_Returns_All_Properties()
    {
        var transport = new SimulatedShellTransport(new SimulatedPhone(), simulateLatency: false);
        await transport.ConnectAsync();

        var result = await transport.ExecuteAsync("getprop");
        Assert.Contains("[ro.product.model]: [Pixel 8]", result.Output);

        var single = await transport.ExecuteAsync("getprop ro.build.version.sdk");
        Assert.Equal("34", single.Output.Trim());
    }
}

public class CommandLimitTests
{
    [Fact]
    public void Splits_Long_Values_By_Byte_Budget()
    {
        var text = new string('ж', 400); // 800 bytes in UTF-8
        var parts = ShellQuote.SplitForCommandLimit(text, 300);

        Assert.True(parts.Count >= 3);
        Assert.Equal(text, string.Concat(parts));
        Assert.All(parts, part => Assert.True(System.Text.Encoding.UTF8.GetByteCount(part) <= 300));
    }

    [Fact]
    public void Detects_Too_Long_Commands()
    {
        Assert.False(ShellQuote.IsTooLong("content query --uri content://a"));
        Assert.True(ShellQuote.IsTooLong(new string('x', 1100)));
    }
}

/// <summary>
/// The vCard export must be foldable: Samsung (and other strict parsers) refuse a file with lines
/// longer than 75 octets, which is what long notes produced.
/// </summary>
public class VCardFoldingTests
{
    [Fact]
    public void Long_Values_Are_Folded_To_75_Octets()
    {
        var contact = new Contact
        {
            FirstName = "Тест",
            LastName = "ДлиннаяЗаметка",
            Note = string.Concat(Enumerable.Repeat("Автосервис: 10:00 – 21:00. Менял шины Паша в августе 2017. ", 40))
        };

        var text = VCardWriter.Write(new[] { contact });
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.All(lines, line => Assert.True(
            System.Text.Encoding.UTF8.GetByteCount(line) <= 75,
            $"строка длиннее 75 байт: {line.Length} символов"));

        Assert.Contains(lines, line => line.StartsWith(' '));
    }

    [Fact]
    public void A_Folded_Contact_Is_Read_Back_Unchanged()
    {
        var note = string.Concat(Enumerable.Repeat("строка с двоеточием: и запятой, и точкой с запятой; ", 30));
        var contact = new Contact { FirstName = "Иван", LastName = "Петров", Note = note };
        contact.Phones.Add(new PhoneEntry { Number = "+79001234567" });

        var text = VCardWriter.Write(new[] { contact });
        var parsed = VCardReader.Read(text);

        Assert.Single(parsed);
        Assert.Equal("Иван", parsed[0].FirstName);
        Assert.Equal(note, parsed[0].Note);
        Assert.Equal("+79001234567", parsed[0].Phones[0].Number);
    }

    [Fact]
    public void Multi_Byte_Characters_Are_Not_Split()
    {
        var contact = new Contact { FirstName = new string('Ж', 200) };

        var text = VCardWriter.Write(new[] { contact });

        Assert.DoesNotContain('\uFFFD', text);
        var parsed = VCardReader.Read(text);
        Assert.Equal(new string('Ж', 200), parsed[0].FirstName);
    }
}
