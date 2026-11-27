using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Models;

/// <summary>Телефон контакта.</summary>
public sealed class PhoneEntry
{
    /// <summary>Идентификатор строки в таблице <c>data</c>; 0 — запись ещё не сохранена.</summary>
    public long DataId { get; set; }

    public string Number { get; set; } = string.Empty;

    /// <summary>Тип из <see cref="ContactsContract.PhoneType"/>.</summary>
    public int Type { get; set; } = ContactsContract.PhoneType.Mobile;

    public string? Label { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Number);

    public PhoneEntry Clone() => new() { DataId = DataId, Number = Number, Type = Type, Label = Label };
}

/// <summary>Адрес электронной почты.</summary>
public sealed class EmailEntry
{
    public long DataId { get; set; }

    public string Address { get; set; } = string.Empty;

    public int Type { get; set; } = ContactsContract.EmailType.Home;

    public string? Label { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Address);

    public EmailEntry Clone() => new() { DataId = DataId, Address = Address, Type = Type, Label = Label };
}

/// <summary>Почтовый адрес.</summary>
public sealed class PostalEntry
{
    public long DataId { get; set; }

    public int Type { get; set; } = ContactsContract.AddressType.Home;

    public string? Label { get; set; }

    public string? Street { get; set; }

    public string? PoBox { get; set; }

    public string? Neighborhood { get; set; }

    public string? City { get; set; }

    public string? Region { get; set; }

    public string? PostCode { get; set; }

    public string? Country { get; set; }

    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Street) && string.IsNullOrWhiteSpace(PoBox) &&
        string.IsNullOrWhiteSpace(Neighborhood) && string.IsNullOrWhiteSpace(City) &&
        string.IsNullOrWhiteSpace(Region) && string.IsNullOrWhiteSpace(PostCode) &&
        string.IsNullOrWhiteSpace(Country);

    public PostalEntry Clone() => new()
    {
        DataId = DataId,
        Type = Type,
        Label = Label,
        Street = Street,
        PoBox = PoBox,
        Neighborhood = Neighborhood,
        City = City,
        Region = Region,
        PostCode = PostCode,
        Country = Country
    };
}

/// <summary>Аккаунт мессенджера.</summary>
public sealed class ImEntry
{
    public long DataId { get; set; }

    public string Handle { get; set; } = string.Empty;

    public int Type { get; set; } = ContactsContract.ImType.Other;

    public string Protocol { get; set; } = ContactsContract.ImProtocol.Custom;

    public string? CustomProtocol { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Handle);

    public ImEntry Clone() => new()
    {
        DataId = DataId,
        Handle = Handle,
        Type = Type,
        Protocol = Protocol,
        CustomProtocol = CustomProtocol
    };
}

/// <summary>Группа контактов.</summary>
public sealed class ContactGroup
{
    public long Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Notes { get; set; }

    public string? AccountName { get; set; }

    public string? AccountType { get; set; }

    public bool Visible { get; set; } = true;

    public override string ToString() => Title;
}

/// <summary>Учётная запись, в которую пишется новый контакт (Google, локальная, WhatsApp…).</summary>
public sealed record ContactAccount(string? Name, string? Type)
{
    public bool IsLocal =>
        string.IsNullOrEmpty(Name) ||
        string.Equals(Type, "LOCAL", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Type, "com.android.contacts.local", StringComparison.OrdinalIgnoreCase);

    public string DisplayName
    {
        get
        {
            if (IsLocal)
            {
                return Loc.T("Локальные (телефон)");
            }

            var type = Type ?? string.Empty;
            if (type.Contains("google", StringComparison.OrdinalIgnoreCase))
            {
                return "Google" + (string.IsNullOrEmpty(Name) ? string.Empty : $" · {Name}");
            }

            if (type.Contains("exchange", StringComparison.OrdinalIgnoreCase))
            {
                return "Exchange" + (string.IsNullOrEmpty(Name) ? string.Empty : $" · {Name}");
            }

            var label = string.IsNullOrEmpty(Name) ? type : $"{Name} ({type})";
            return label.Length == 0 ? Loc.T("Локальные (телефон)") : label;
        }
    }

    public override string ToString() => DisplayName;
}

/// <summary>
/// Контакт Android. Соответствует одной строке таблицы <c>raw_contacts</c> и связанным строкам <c>data</c>.
/// </summary>
public sealed class Contact
{
    /// <summary>_id в таблице raw_contacts. 0 — контакт ещё не создан на телефоне.</summary>
    public long RawContactId { get; set; }

    /// <summary>contact_id — идентификатор агрегированного контакта (склейка raw_contacts).</summary>
    public long? ContactId { get; set; }

    public string? DisplayName { get; set; }

    public string? FirstName { get; set; }

    public string? LastName { get; set; }

    public string? MiddleName { get; set; }

    public string? Prefix { get; set; }

    public string? Suffix { get; set; }

    /// <summary>_id строки mimetype=name в таблице data (0 — строка ещё не создана).</summary>
    public long NameDataId { get; set; }

    public string? AccountName { get; set; }

    public string? AccountType { get; set; }

    public bool Starred { get; set; }

    public string? Note { get; set; }

    public long NoteDataId { get; set; }

    public string? Nickname { get; set; }

    public long NicknameDataId { get; set; }

    public string? Organization { get; set; }

    public string? JobTitle { get; set; }

    public string? Department { get; set; }

    /// <summary>Тип организации (data3).</summary>
    public int OrganizationType { get; set; }

    public long OrganizationDataId { get; set; }

    public string? Website { get; set; }

    public int WebsiteType { get; set; } = ContactsContract.WebsiteType.Homepage;

    public long WebsiteDataId { get; set; }

    /// <summary>День рождения в формате <c>yyyy-MM-dd</c> (или <c>--MM-dd</c>, если год неизвестен).</summary>
    public string? Birthday { get; set; }

    public long BirthdayDataId { get; set; }

    /// <summary>Идентификаторы групп, в которых состоит контакт.</summary>
    public List<long> GroupIds { get; } = new();

    /// <summary>
    /// Все raw_contacts, из которых собран контакт. Android склеивает записи (например,
    /// номер из телефона + профиль Telegram) в один контакт с общим <see cref="ContactId"/>,
    /// поэтому в списке показывается одна строка, а редактирование идёт по основной записи.
    /// </summary>
    public List<long> MergedRawContactIds { get; } = new();

    /// <summary>Сколько исходных записей объединено (1 — обычный контакт).</summary>
    public int MergedCount => Math.Max(1, MergedRawContactIds.Count);

    /// <summary>Контакт принадлежит стороннему приложению (Telegram, WhatsApp, Viber…).</summary>
    public bool IsAppContact { get; set; }

    /// <summary>Откуда контакт — для отображения в таблице.</summary>
    public string SourceDisplay =>
        Android.ContactAccountClassifier.Describe(AccountType);

    public List<PhoneEntry> Phones { get; } = new();

    public List<EmailEntry> Emails { get; } = new();

    public List<PostalEntry> Addresses { get; } = new();

    public List<ImEntry> Ims { get; } = new();

    /// <summary>Имя для отображения с учётом пустых полей.</summary>
    public string EffectiveDisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(DisplayName))
            {
                return DisplayName!.Trim();
            }

            var composed = string.Join(' ', new[] { FirstName, MiddleName, LastName }
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!.Trim()));

            if (composed.Length > 0)
            {
                return composed;
            }

            if (!string.IsNullOrWhiteSpace(Organization))
            {
                return Organization!.Trim();
            }

            if (!string.IsNullOrWhiteSpace(Note))
            {
                return Note!.Trim();
            }

            return string.Empty;
        }
    }

    /// <summary>Первый номер с типом «мобильный» (либо первый номер вообще) — для колонки «Mobile».</summary>
    public string PrimaryMobile =>
        Phones.FirstOrDefault(p => p.Type == ContactsContract.PhoneType.Mobile)?.Number
        ?? Phones.FirstOrDefault()?.Number
        ?? string.Empty;

    public string PrimaryEmail => Emails.FirstOrDefault()?.Address ?? string.Empty;

    /// <summary>Второй мобильный номер (для колонки «Mobile 2»).</summary>
    public string SecondaryMobile
    {
        get
        {
            var mobiles = Phones.Where(p => p.Type == ContactsContract.PhoneType.Mobile).ToList();
            if (mobiles.Count > 1)
            {
                return mobiles[1].Number;
            }

            return Phones.Count > 1 ? Phones[1].Number : string.Empty;
        }
    }

    /// <summary>Домашний телефон.</summary>
    public string HomePhone =>
        Phones.FirstOrDefault(p => p.Type is ContactsContract.PhoneType.Home or ContactsContract.PhoneType.FaxHome)?.Number
        ?? string.Empty;

    /// <summary>Рабочий телефон.</summary>
    public string WorkPhone =>
        Phones.FirstOrDefault(p => p.Type is ContactsContract.PhoneType.Work
            or ContactsContract.PhoneType.WorkMobile
            or ContactsContract.PhoneType.CompanyMain)?.Number
        ?? string.Empty;

    /// <summary>Дополнительный рабочий номер (для колонки «Work 2»).</summary>
    public string SecondaryWorkPhone
    {
        get
        {
            var work = Phones.Where(p => p.Type is ContactsContract.PhoneType.Work
                or ContactsContract.PhoneType.WorkMobile
                or ContactsContract.PhoneType.CompanyMain).ToList();
            return work.Count > 1 ? work[1].Number : string.Empty;
        }
    }

    /// <summary>Пометка «избранный» для таблицы.</summary>
    public string StarMark => Starred ? "★" : string.Empty;

    /// <summary>Краткий список типов номеров, например «моб., дом.»</summary>
    public string PhonesSummary => string.Join(", ", Phones.Select(p => p.Number));

    /// <summary>Полное имя в формате «Фамилия Имя» для сортировки.</summary>
    public string SortName
    {
        get
        {
            var last = LastName?.Trim() ?? string.Empty;
            var first = FirstName?.Trim() ?? string.Empty;
            var name = (last + " " + first).Trim();
            return name.Length > 0 ? name : EffectiveDisplayName;
        }
    }

    public bool IsPersisted => RawContactId > 0;

    /// <summary>Отображаемое имя аккаунта.</summary>
    public string AccountDisplay => new ContactAccount(AccountName, AccountType).DisplayName;

    /// <summary>Глубокая копия — используется при редактировании в диалоге.</summary>
    public Contact Clone()
    {
        var copy = new Contact
        {
            RawContactId = RawContactId,
            ContactId = ContactId,
            DisplayName = DisplayName,
            FirstName = FirstName,
            LastName = LastName,
            MiddleName = MiddleName,
            Prefix = Prefix,
            Suffix = Suffix,
            NameDataId = NameDataId,
            AccountName = AccountName,
            AccountType = AccountType,
            IsAppContact = IsAppContact,
            Starred = Starred,
            Note = Note,
            NoteDataId = NoteDataId,
            Nickname = Nickname,
            NicknameDataId = NicknameDataId,
            Organization = Organization,
            JobTitle = JobTitle,
            Department = Department,
            OrganizationType = OrganizationType,
            OrganizationDataId = OrganizationDataId,
            Website = Website,
            WebsiteType = WebsiteType,
            WebsiteDataId = WebsiteDataId,
            Birthday = Birthday,
            BirthdayDataId = BirthdayDataId
        };

        copy.GroupIds.AddRange(GroupIds);
        copy.MergedRawContactIds.AddRange(MergedRawContactIds);
        copy.Phones.AddRange(Phones.Select(p => p.Clone()));
        copy.Emails.AddRange(Emails.Select(e => e.Clone()));
        copy.Addresses.AddRange(Addresses.Select(a => a.Clone()));
        copy.Ims.AddRange(Ims.Select(i => i.Clone()));
        return copy;
    }

    public override string ToString() => $"{EffectiveDisplayName} (raw={RawContactId})";
}
