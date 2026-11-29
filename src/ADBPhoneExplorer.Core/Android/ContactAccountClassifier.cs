using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Android;

/// <summary>
/// Classification of contact sources: the phone's address book or a third-party app.
/// </summary>
/// <remarks>
/// Android stores contacts in «accounts» (raw_contacts.account_type). The address book is
/// the phone's local account (on Samsung <c>vnd.sec.contact.phone</c>), the SIM, as well as
/// cloud address books (Google, Exchange) that the stock contacts app
/// shows as ordinary contacts. App accounts (Telegram, WhatsApp, Viber, Meet…)
/// use their package name as the type — those are hidden by default.
/// </remarks>
public static class ContactAccountClassifier
{
    /// <summary>Account types that are considered the phone's address book.</summary>
    private static readonly string[] PhoneBookTypes =
    {
        "vnd.sec.contact.phone",
        "vnd.sec.contact.sim",
        "com.android.contacts.local",
        "com.android.contacts",
        "com.android.exchange",
        "com.google",
        "com.google.android.gm.exchange",
        "com.samsung.android.contacts",
        "com.sec.android.app.samsungapps.contacts",
        "local"
    };

    /// <summary>Known apps whose contacts are not part of the address book.</summary>
    private static readonly string[] KnownAppTypes =
    {
        "org.telegram.messenger",
        "com.whatsapp",
        "com.viber.voip",
        "com.google.android.apps.tachyon",
        "com.skype.raider",
        "com.microsoft.teams",
        "com.linkedin.android",
        "com.facebook.katana",
        "com.instagram.android",
        "com.twitter.android",
        "com.discord",
        "org.thoughtcrime.securesms"
    };

    /// <summary>true if the account is the phone's address book.</summary>
    public static bool IsPhoneBook(string? accountType)
    {
        var type = accountType?.Trim();
        if (string.IsNullOrEmpty(type))
        {
            // Local contacts without an account are the address book itself.
            return true;
        }

        foreach (var known in PhoneBookTypes)
        {
            if (string.Equals(type, known, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // Vendor local accounts: *local, *.local, vnd.sec.contact.*
        return type.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
               type.EndsWith("contact.local", StringComparison.OrdinalIgnoreCase) ||
               type.StartsWith("vnd.sec.contact.phone", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>true if the account belongs to an app (Telegram, WhatsApp, Viber…).</summary>
    public static bool IsAppAccount(string? accountType) => !IsPhoneBook(accountType);

    /// <summary>Human-readable source name for the UI.</summary>
    public static string Describe(string? accountType)
    {
        var type = accountType?.Trim();
        if (string.IsNullOrEmpty(type))
        {
            return Loc.T("Локальные (телефон)");
        }

        foreach (var (known, label) in AppLabels)
        {
            if (type.StartsWith(known, StringComparison.OrdinalIgnoreCase))
            {
                return label;
            }
        }

        if (IsPhoneBook(type))
        {
            return Loc.T("Записная книжка телефона");
        }

        // Unknown type — show it as is so it is clear where the contact comes from.
        return type;
    }

    private static readonly (string Type, string Label)[] AppLabels =
    {
        ("org.telegram.messenger", "Telegram"),
        ("com.whatsapp", "WhatsApp"),
        ("com.viber.voip", "Viber"),
        ("com.google.android.apps.tachyon", "Google Meet"),
        ("com.skype.raider", "Skype"),
        ("com.microsoft.teams", "Microsoft Teams"),
        ("com.linkedin.android", "LinkedIn"),
        ("com.facebook.katana", "Facebook"),
        ("com.instagram.android", "Instagram"),
        ("com.discord", "Discord"),
        ("org.thoughtcrime.securesms", "Signal")
    };
}
