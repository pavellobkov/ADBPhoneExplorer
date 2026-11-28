using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Android;

/// <summary>
/// Android contacts content provider constants
/// (<c>com.android.providers.contacts</c> / ContactsContract).
/// </summary>
/// <remarks>
/// A contact's data physically lives in two tables:
/// <list type="bullet">
/// <item><c>raw_contacts</c> — the "raw" contact: one row per account (Google, local, WhatsApp…);</item>
/// <item><c>data</c> — all contact fields: name, phones, e-mail, addresses, notes, etc.
/// Every row belongs to a <c>raw_contact_id</c> and has a <c>mimetype</c>.</item>
/// </list>
/// The aggregated contact shown in the UI is a merge of several raw_contacts.
/// </remarks>
public static class ContactsContract
{
    /// <summary>Contacts provider authority.</summary>
    public const string Authority = "com.android.contacts";

    /// <summary>Provider base URI.</summary>
    public const string BaseUri = "content://" + Authority;

    /// <summary>"Raw" contacts table.</summary>
    public const string RawContactsUri = BaseUri + "/raw_contacts";

    /// <summary>Data table (all fields of all contacts).</summary>
    public const string DataUri = BaseUri + "/data";

    /// <summary>Aggregated contacts.</summary>
    public const string ContactsUri = BaseUri + "/contacts";

    /// <summary>Contact groups.</summary>
    public const string GroupsUri = BaseUri + "/groups";

    /// <summary>Phone view (mimetype=phone_v2 rows only).</summary>
    public const string PhonesUri = BaseUri + "/data/phones";

    /// <summary>E-mail view.</summary>
    public const string EmailsUri = BaseUri + "/data/emails";

    /// <summary>Accounts writable for contacts (Android 4+).</summary>
    public const string AccountsUri = BaseUri + "/accounts";

    /// <summary>Row types of the <c>data</c> table.</summary>
    public static class Mimetype
    {
        public const string Name = "vnd.android.cursor.item/name";
        public const string Phone = "vnd.android.cursor.item/phone_v2";
        public const string Email = "vnd.android.cursor.item/email_v2";
        public const string Postal = "vnd.android.cursor.item/postal-address_v2";
        public const string Note = "vnd.android.cursor.item/note";
        public const string Nickname = "vnd.android.cursor.item/nickname";
        public const string Organization = "vnd.android.cursor.item/organization";
        public const string Im = "vnd.android.cursor.item/im";
        public const string Website = "vnd.android.cursor.item/website";
        public const string Event = "vnd.android.cursor.item/event";
        public const string GroupMembership = "vnd.android.cursor.item/group_membership";
        public const string Photo = "vnd.android.cursor.item/photo";

        /// <summary>Samsung and some firmware store events (birthdays) under this name.</summary>
        public const string ContactEvent = "vnd.android.cursor.item/contact_event";

        /// <summary>All event mimetype variants.</summary>
        public static readonly string[] EventAliases = { Event, ContactEvent, "vnd.android.cursor.item/birthday" };
        public const string Relation = "vnd.android.cursor.item/relation";
    }

    /// <summary>
    /// Stable numeric mimetype identifiers. They are hard-coded in ContactsProvider and are
    /// the same on every Android version, which makes them handy in <c>--where</c>
    /// (no string escaping problems inside the SQL condition).
    /// </summary>
    public static class MimetypeId
    {
        public const long Email = 1;
        public const long Im = 2;
        public const long Nickname = 3;
        public const long Note = 4;
        public const long Name = 5;
        public const long Organization = 6;
        public const long Phone = 7;
        public const long Postal = 8;
        public const long GroupMembership = 9;
        public const long Photo = 10;
        public const long Website = 11;
        public const long Event = 12;
        public const long Relation = 13;
        public const long SipAddress = 14;

        public static string NameOf(long id) => id switch
        {
            Email => Mimetype.Email,
            Im => Mimetype.Im,
            Nickname => Mimetype.Nickname,
            Note => Mimetype.Note,
            Name => Mimetype.Name,
            Organization => Mimetype.Organization,
            Phone => Mimetype.Phone,
            Postal => Mimetype.Postal,
            GroupMembership => Mimetype.GroupMembership,
            Photo => Mimetype.Photo,
            Website => Mimetype.Website,
            Event => Mimetype.Event,
            Relation => Mimetype.Relation,
            SipAddress => "vnd.android.cursor.item/sip_address",
            _ => "unknown"
        };

        public static long FromMimetype(string mimetype) => mimetype switch
        {
            Mimetype.Email => Email,
            Mimetype.Im => Im,
            Mimetype.Nickname => Nickname,
            Mimetype.Note => Note,
            Mimetype.Name => Name,
            Mimetype.Organization => Organization,
            Mimetype.Phone => Phone,
            Mimetype.Postal => Postal,
            Mimetype.GroupMembership => GroupMembership,
            Mimetype.Photo => Photo,
            Mimetype.Website => Website,
            Mimetype.Event => Event,
            Mimetype.Relation => Relation,
            _ => 0
        };
    }

    /// <summary>
    /// Mimetypes of <c>data</c> rows that the application actually parses.
    /// </summary>
    /// <remarks>
    /// The <c>data</c> table holds more than the phone book: third-party applications
    /// (Telegram, Viber, WhatsApp, Meet…) keep their rows there — calls, profiles, avatars.
    /// On a typical phone those are the majority of rows (41 400 out of 49 900), and pulling
    /// them through adb just to drop them in memory is pointless: contact loading becomes
    /// several times slower. So the filter is applied in the <c>content query</c> itself.
    /// </remarks>
    public static readonly string[] ReadableMimetypes =
    {
        Mimetype.Name,
        Mimetype.Phone,
        Mimetype.Email,
        Mimetype.Postal,
        Mimetype.Note,
        Mimetype.Nickname,
        Mimetype.Organization,
        Mimetype.Im,
        Mimetype.Website,
        Mimetype.Event,
        Mimetype.ContactEvent,
        "vnd.android.cursor.item/birthday",
        Mimetype.GroupMembership,
        Mimetype.Photo
    };

    /// <summary>Ready <c>--where</c> SQL condition for reading <c>data</c> rows.</summary>
    public static readonly string ReadableMimetypeWhere =
        "mimetype IN (" + string.Join(",", ReadableMimetypes.Select(ShellQuote.SqlString)) + ")";

    /// <summary>Columns requested from <c>raw_contacts</c>.</summary>
    public static readonly string[] RawContactProjection =
    {
        "_id",
        "contact_id",
        "display_name",
        "account_name",
        "account_type",
        "starred",
        "deleted"
    };

    /// <summary>Columns requested from <c>data</c>.</summary>
    public static readonly string[] DataProjection =
    {
        "_id",
        "raw_contact_id",
        "mimetype",
        "data1",
        "data2",
        "data3",
        "data4",
        "data5",
        "data6",
        "data7",
        "data8",
        "data9",
        "data10"
    };

    /// <summary>Group columns.</summary>
    public static readonly string[] GroupProjection =
    {
        "_id",
        "title",
        "notes",
        "account_name",
        "account_type",
        "group_visible"
    };

    /// <summary>Phone types (<c>data2</c> for mimetype phone_v2).</summary>
    public static class PhoneType
    {
        public const int Custom = 0;
        public const int Home = 1;
        public const int Mobile = 2;
        public const int Work = 3;
        public const int Fax = 4;
        public const int FaxHome = 5;
        public const int Pager = 6;
        public const int Other = 7;
        public const int Callback = 8;
        public const int Car = 9;
        public const int CompanyMain = 10;
        public const int Isdn = 11;
        public const int Main = 12;
        public const int OtherFax = 13;
        public const int Radio = 14;
        public const int Telex = 15;
        public const int TtyTdd = 16;
        public const int WorkMobile = 17;
        public const int WorkPager = 18;
        public const int Assistant = 19;
        public const int Mms = 20;

        public static string DisplayName(int type) => type switch
        {
            Home => Loc.T("Домашний"),
            Mobile => Loc.T("Мобильный"),
            Work => Loc.T("Рабочий"),
            Fax => Loc.T("Факс (работа)"),
            FaxHome => Loc.T("Факс (дом)"),
            Pager => Loc.T("Пейджер"),
            Other => Loc.T("Другой"),
            Callback => Loc.T("Обратный звонок"),
            Car => Loc.T("Автомобиль"),
            CompanyMain => Loc.T("Компания"),
            Isdn => "ISDN",
            Main => Loc.T("Основной"),
            OtherFax => Loc.T("Другой факс"),
            Radio => Loc.T("Рация"),
            Telex => Loc.T("Телекс"),
            TtyTdd => "TTY/TDD",
            WorkMobile => Loc.T("Мобильный (работа)"),
            WorkPager => Loc.T("Пейджер (работа)"),
            Assistant => Loc.T("Ассистент"),
            Mms => "MMS",
            _ => Loc.T("Другой")
        };
    }

    /// <summary>E-mail types (<c>data2</c> for mimetype email_v2).</summary>
    public static class EmailType
    {
        public const int Custom = 0;
        public const int Home = 1;
        public const int Work = 2;
        public const int Other = 3;
        public const int Mobile = 4;

        public static string DisplayName(int type) => type switch
        {
            Home => Loc.T("Личный"),
            Work => Loc.T("Рабочий"),
            Other => Loc.T("Другой"),
            Mobile => Loc.T("Мобильный"),
            _ => Loc.T("Другой")
        };
    }

    /// <summary>Address types (<c>data2</c> for mimetype postal-address_v2).</summary>
    public static class AddressType
    {
        public const int Custom = 0;
        public const int Home = 1;
        public const int Work = 2;
        public const int Other = 3;

        public static string DisplayName(int type) => type switch
        {
            Home => Loc.T("Домашний"),
            Work => Loc.T("Рабочий"),
            Other => Loc.T("Другой"),
            _ => Loc.T("Другой")
        };
    }

    /// <summary>Messenger types (<c>data2</c> for mimetype im).</summary>
    public static class ImType
    {
        public const int Custom = 0;
        public const int Home = 1;
        public const int Work = 2;
        public const int Other = 3;
        public const int Main = 4;

        public static string DisplayName(int type) => type switch
        {
            Home => Loc.T("Домашний"),
            Work => Loc.T("Рабочий"),
            Other => Loc.T("Другой"),
            Main => Loc.T("Основной"),
            _ => Loc.T("Другой")
        };
    }

    /// <summary>Messenger protocols (<c>data5</c>).</summary>
    public static class ImProtocol
    {
        public const string Custom = "custom";
        public const string Aim = "aim";
        public const string Msn = "msn";
        public const string Yahoo = "yahoo";
        public const string Skype = "skype";
        public const string Qq = "qq";
        public const string GoogleTalk = "gtalk";
        public const string Icq = "icq";
        public const string Jabber = "jabber";
        public const string Telegram = "telegram";

        public static readonly (string Value, string Label)[] All =
        {
            ("custom", "Другой"),
            ("skype", "Skype"),
            ("telegram", "Telegram"),
            ("gtalk", "Google Talk"),
            ("jabber", "Jabber"),
            ("icq", "ICQ"),
            ("aim", "AIM"),
            ("msn", "MSN"),
            ("yahoo", "Yahoo"),
            ("qq", "QQ")
        };

        public static string DisplayName(string? protocol)
        {
            if (string.IsNullOrEmpty(protocol))
            {
                return Loc.T("Другой");
            }

            foreach (var (value, label) in All)
            {
                if (string.Equals(value, protocol, StringComparison.OrdinalIgnoreCase))
                {
                    return label;
                }
            }

            return protocol;
        }
    }

    /// <summary>Event types (<c>data2</c> for mimetype event) — birthdays and similar.</summary>
    public static class EventType
    {
        public const int Custom = 0;
        public const int Anniversary = 1;
        public const int Other = 2;
        public const int Birthday = 3;

        public static string DisplayName(int type) => type switch
        {
            Anniversary => Loc.T("Годовщина"),
            Other => Loc.T("Другое событие"),
            Birthday => Loc.T("День рождения"),
            _ => Loc.T("Другое")
        };
    }

    /// <summary>Website types (<c>data2</c> for mimetype website).</summary>
    public static class WebsiteType
    {
        public const int Custom = 0;
        public const int Homepage = 1;
        public const int Blog = 2;
        public const int Profile = 3;
        public const int Ftp = 4;
        public const int Other = 5;

        public static string DisplayName(int type) => type switch
        {
            Homepage => Loc.T("Домашняя страница"),
            Blog => Loc.T("Блог"),
            Profile => Loc.T("Профиль"),
            Ftp => "FTP",
            Other => Loc.T("Другой"),
            _ => Loc.T("Другой")
        };
    }

    /// <summary>Whether a mimetype is an event (birthday, anniversary).</summary>
    public static bool IsEventMimetype(string? mimetype) =>
        !string.IsNullOrEmpty(mimetype) &&
        (mimetype == Mimetype.Event || mimetype == Mimetype.ContactEvent ||
         mimetype.EndsWith("contact_event", StringComparison.OrdinalIgnoreCase) ||
         mimetype.EndsWith("/birthday", StringComparison.OrdinalIgnoreCase));

    /// <summary><c>raw_contacts</c> columns needed to create a contact.</summary>
    public const string ColumnRawContactId = "_id";

    public const string ColumnDataId = "_id";

    public const string ColumnRawContactRef = "raw_contact_id";

    public const string ColumnMimetype = "mimetype";
}
