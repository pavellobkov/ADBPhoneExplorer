using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Android;

/// <summary>
/// Константы контент-провайдера контактов Android
/// (<c>com.android.providers.contacts</c> / ContactsContract).
/// </summary>
/// <remarks>
/// Данные контакта физически лежат в двух таблицах:
/// <list type="bullet">
/// <item><c>raw_contacts</c> — «сырой» контакт: одна строка на аккаунт (Google, локальный, WhatsApp…);</item>
/// <item><c>data</c> — все поля контакта: имя, телефоны, e-mail, адреса, заметки и т.д.
/// Каждая строка привязана к <c>raw_contact_id</c> и имеет тип <c>mimetype</c>.</item>
/// </list>
/// Итоговый (агрегированный) контакт в UI — это результат склейки нескольких raw_contacts.
/// </remarks>
public static class ContactsContract
{
    /// <summary>Authority провайдера контактов.</summary>
    public const string Authority = "com.android.contacts";

    /// <summary>Базовый URI провайдера.</summary>
    public const string BaseUri = "content://" + Authority;

    /// <summary>Таблица «сырых» контактов.</summary>
    public const string RawContactsUri = BaseUri + "/raw_contacts";

    /// <summary>Таблица данных (все поля всех контактов).</summary>
    public const string DataUri = BaseUri + "/data";

    /// <summary>Агрегированные контакты.</summary>
    public const string ContactsUri = BaseUri + "/contacts";

    /// <summary>Группы контактов.</summary>
    public const string GroupsUri = BaseUri + "/groups";

    /// <summary>Представление телефонов (только строки mimetype=phone_v2).</summary>
    public const string PhonesUri = BaseUri + "/data/phones";

    /// <summary>Представление e-mail.</summary>
    public const string EmailsUri = BaseUri + "/data/emails";

    /// <summary>Учётные записи, доступные для записи контактов (Android 4+).</summary>
    public const string AccountsUri = BaseUri + "/accounts";

    /// <summary>Типы строк таблицы <c>data</c>.</summary>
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

        /// <summary>Samsung и часть прошивок хранят события (дни рождения) под этим именем.</summary>
        public const string ContactEvent = "vnd.android.cursor.item/contact_event";

        /// <summary>Все варианты mimetype события.</summary>
        public static readonly string[] EventAliases = { Event, ContactEvent, "vnd.android.cursor.item/birthday" };
        public const string Relation = "vnd.android.cursor.item/relation";
    }

    /// <summary>
    /// Стабильные числовые идентификаторы mimetype'ов. Они жёстко зашиты в ContactsProvider
    /// и одинаковы на всех версиях Android, поэтому их удобно использовать в <c>--where</c>
    /// (избавляет от проблем с экранированием строк в SQL-условии).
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

    /// <summary>Колонки, которые запрашиваются из <c>raw_contacts</c>.</summary>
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

    /// <summary>Колонки, которые запрашиваются из <c>data</c>.</summary>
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

    /// <summary>Колонки групп.</summary>
    public static readonly string[] GroupProjection =
    {
        "_id",
        "title",
        "notes",
        "account_name",
        "account_type",
        "group_visible"
    };

    /// <summary>Типы телефонов (поле <c>data2</c> для mimetype phone_v2).</summary>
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

    /// <summary>Типы e-mail (поле <c>data2</c> для mimetype email_v2).</summary>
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

    /// <summary>Типы адреса (поле <c>data2</c> для mimetype postal-address_v2).</summary>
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

    /// <summary>Типы мессенджеров (поле <c>data2</c> для mimetype im).</summary>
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

    /// <summary>Протоколы мессенджеров (поле <c>data5</c>).</summary>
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

    /// <summary>Типы событий (поле <c>data2</c> для mimetype event) — день рождения и т.п.</summary>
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

    /// <summary>Типы сайтов (поле <c>data2</c> для mimetype website).</summary>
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

    /// <summary>Относится ли mimetype к событиям (день рождения, годовщина).</summary>
    public static bool IsEventMimetype(string? mimetype) =>
        !string.IsNullOrEmpty(mimetype) &&
        (mimetype == Mimetype.Event || mimetype == Mimetype.ContactEvent ||
         mimetype.EndsWith("contact_event", StringComparison.OrdinalIgnoreCase) ||
         mimetype.EndsWith("/birthday", StringComparison.OrdinalIgnoreCase));

    /// <summary>Колонки таблицы <c>raw_contacts</c>, нужные для создания контакта.</summary>
    public const string ColumnRawContactId = "_id";

    public const string ColumnDataId = "_id";

    public const string ColumnRawContactRef = "raw_contact_id";

    public const string ColumnMimetype = "mimetype";
}
