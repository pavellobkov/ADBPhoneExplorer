using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Android;

/// <summary>
/// Классификация источников контактов: записная книжка телефона или стороннее приложение.
/// </summary>
/// <remarks>
/// Android хранит контакты в «аккаунтах» (raw_contacts.account_type). Записная книжка —
/// это локальный аккаунт телефона (у Samsung <c>vnd.sec.contact.phone</c>), SIM, а также
/// облачные адресные книги (Google, Exchange), которые штатное приложение контактов
/// показывает как обычные контакты. Аккаунты приложений (Telegram, WhatsApp, Viber, Meet…)
/// используют в качестве типа имя своего пакета — их и скрываем по умолчанию.
/// </remarks>
public static class ContactAccountClassifier
{
    /// <summary>Типы аккаунтов, которые считаются записной книжкой телефона.</summary>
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

    /// <summary>Известные приложения, контакты которых не входят в записную книжку.</summary>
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

    /// <summary>true, если аккаунт — записная книжка телефона.</summary>
    public static bool IsPhoneBook(string? accountType)
    {
        var type = accountType?.Trim();
        if (string.IsNullOrEmpty(type))
        {
            // Локальные контакты без аккаунта — это и есть записная книжка.
            return true;
        }

        foreach (var known in PhoneBookTypes)
        {
            if (string.Equals(type, known, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // Локальные аккаунты вендоров: *local, *.local, vnd.sec.contact.*
        return type.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
               type.EndsWith("contact.local", StringComparison.OrdinalIgnoreCase) ||
               type.StartsWith("vnd.sec.contact.phone", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>true, если аккаунт принадлежит приложению (Telegram, WhatsApp, Viber…).</summary>
    public static bool IsAppAccount(string? accountType) => !IsPhoneBook(accountType);

    /// <summary>Понятное название источника для интерфейса.</summary>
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

        // Неизвестный тип — показываем как есть, чтобы было понятно, откуда контакт.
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
