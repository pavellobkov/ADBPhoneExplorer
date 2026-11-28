using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Models;

/// <summary>Contact phone number.</summary>
public sealed class PhoneEntry
{
    /// <summary>Row ID in the <c>data</c> table; 0 — the record is not saved yet.</summary>
    public long DataId { get; set; }

    public string Number { get; set; } = string.Empty;

    /// <summary>Type from <see cref="ContactsContract.PhoneType"/>.</summary>
    public int Type { get; set; } = ContactsContract.PhoneType.Mobile;

    public string? Label { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Number);

    public PhoneEntry Clone() => new() { DataId = DataId, Number = Number, Type = Type, Label = Label };
}

/// <summary>E-mail address.</summary>
public sealed class EmailEntry
{
    public long DataId { get; set; }

    public string Address { get; set; } = string.Empty;

    public int Type { get; set; } = ContactsContract.EmailType.Home;

    public string? Label { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Address);

    public EmailEntry Clone() => new() { DataId = DataId, Address = Address, Type = Type, Label = Label };
}

/// <summary>Postal address.</summary>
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

/// <summary>Messenger account.</summary>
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

/// <summary>Contact group.</summary>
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

/// <summary>Account that a new contact is written to (Google, local, WhatsApp…).</summary>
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
/// Android contact. Corresponds to one row of the <c>raw_contacts</c> table and the related <c>data</c> rows.
/// </summary>
public sealed class Contact
{
    /// <summary>_id in the raw_contacts table. 0 — the contact has not been created on the phone yet.</summary>
    public long RawContactId { get; set; }

    /// <summary>contact_id — identifier of the aggregated contact (merge of raw_contacts).</summary>
    public long? ContactId { get; set; }

    public string? DisplayName { get; set; }

    public string? FirstName { get; set; }

    public string? LastName { get; set; }

    public string? MiddleName { get; set; }

    public string? Prefix { get; set; }

    public string? Suffix { get; set; }

    /// <summary>_id of the mimetype=name row in the data table (0 — the row has not been created yet).</summary>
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

    /// <summary>Organization type (data3).</summary>
    public int OrganizationType { get; set; }

    public long OrganizationDataId { get; set; }

    public string? Website { get; set; }

    public int WebsiteType { get; set; } = ContactsContract.WebsiteType.Homepage;

    public long WebsiteDataId { get; set; }

    /// <summary>Birthday in the <c>yyyy-MM-dd</c> format (or <c>--MM-dd</c> if the year is unknown).</summary>
    public string? Birthday { get; set; }

    public long BirthdayDataId { get; set; }

    /// <summary>IDs of the groups the contact belongs to.</summary>
    public List<long> GroupIds { get; } = new();

    /// <summary>
    /// All raw_contacts the contact was assembled from. Android merges records (for example,
    /// a number from the phone + a Telegram profile) into one contact with a shared <see cref="ContactId"/>,
    /// so the list shows a single row while editing goes through the primary record.
    /// </summary>
    public List<long> MergedRawContactIds { get; } = new();

    /// <summary>How many source records are merged (1 — an ordinary contact).</summary>
    public int MergedCount => Math.Max(1, MergedRawContactIds.Count);

    /// <summary>The contact belongs to a third-party app (Telegram, WhatsApp, Viber…).</summary>
    public bool IsAppContact { get; set; }

    /// <summary>Where the contact comes from — for display in the table.</summary>
    public string SourceDisplay =>
        Android.ContactAccountClassifier.Describe(AccountType);

    public List<PhoneEntry> Phones { get; } = new();

    public List<EmailEntry> Emails { get; } = new();

    public List<PostalEntry> Addresses { get; } = new();

    public List<ImEntry> Ims { get; } = new();

    /// <summary>Display name taking empty fields into account.</summary>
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

    /// <summary>The first number of type «mobile» (or the first number at all) — for the «Mobile» column.</summary>
    public string PrimaryMobile =>
        Phones.FirstOrDefault(p => p.Type == ContactsContract.PhoneType.Mobile)?.Number
        ?? Phones.FirstOrDefault()?.Number
        ?? string.Empty;

    public string PrimaryEmail => Emails.FirstOrDefault()?.Address ?? string.Empty;

    /// <summary>The second mobile number (for the «Mobile 2» column).</summary>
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

    /// <summary>Home phone.</summary>
    public string HomePhone =>
        Phones.FirstOrDefault(p => p.Type is ContactsContract.PhoneType.Home or ContactsContract.PhoneType.FaxHome)?.Number
        ?? string.Empty;

    /// <summary>Work phone.</summary>
    public string WorkPhone =>
        Phones.FirstOrDefault(p => p.Type is ContactsContract.PhoneType.Work
            or ContactsContract.PhoneType.WorkMobile
            or ContactsContract.PhoneType.CompanyMain)?.Number
        ?? string.Empty;

    /// <summary>Additional work number (for the «Work 2» column).</summary>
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

    /// <summary>The «favorite» mark for the table.</summary>
    public string StarMark => Starred ? "★" : string.Empty;

    /// <summary>Short list of number types, for example «mob., home».</summary>
    public string PhonesSummary => string.Join(", ", Phones.Select(p => p.Number));

    /// <summary>Full name in the «Last Name First Name» format for sorting.</summary>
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

    /// <summary>Display name of the account.</summary>
    public string AccountDisplay => new ContactAccount(AccountName, AccountType).DisplayName;

    /// <summary>Deep copy — used when editing in the dialog.</summary>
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
