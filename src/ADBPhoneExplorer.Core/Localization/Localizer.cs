using System.ComponentModel;
using System.Globalization;

namespace ADBPhoneExplorer.Core.Localization;

/// <summary>Interface language.</summary>
public enum Language
{
    /// <summary>English — the default language.</summary>
    English = 0,

    Russian = 1,
    German = 2,
    Greek = 3,
    Spanish = 4,
    French = 5,
    Italian = 6,
    Kazakh = 7,
    Serbian = 8
}

/// <summary>Information about the supported languages.</summary>
public static class LanguageInfo
{
    /// <summary>All languages in display order.</summary>
    public static readonly Language[] All =
    {
        Language.English,
        Language.Russian,
        Language.German,
        Language.Greek,
        Language.Spanish,
        Language.French,
        Language.Italian,
        Language.Kazakh,
        Language.Serbian
    };

    /// <summary>Language code (for settings files and OS settings).</summary>
    public static string Code(this Language language) => language switch
    {
        Language.Russian => "ru",
        Language.German => "de",
        Language.Greek => "el",
        Language.Spanish => "es",
        Language.French => "fr",
        Language.Italian => "it",
        Language.Kazakh => "kk",
        Language.Serbian => "sr",
        _ => "en"
    };

    /// <summary>Language name in the language itself — the way users recognise it.</summary>
    public static string NativeName(this Language language) => language switch
    {
        Language.Russian => "Русский",
        Language.German => "Deutsch",
        Language.Greek => "Ελληνικά",
        Language.Spanish => "Español",
        Language.French => "Français",
        Language.Italian => "Italiano",
        Language.Kazakh => "Қазақша",
        Language.Serbian => "Српски",
        _ => "English"
    };

    /// <summary>Resolves a language by code, falling back to English.</summary>
    public static Language FromCode(string? code) => code?.Trim().ToLowerInvariant() switch
    {
        "ru" or "ru-ru" or "ru_ru" => Language.Russian,
        "de" or "de-de" or "de_de" => Language.German,
        "el" or "el-gr" or "el_gr" => Language.Greek,
        "es" or "es-es" or "es_es" => Language.Spanish,
        "fr" or "fr-fr" or "fr_fr" => Language.French,
        "it" or "it-it" or "it_it" => Language.Italian,
        "kk" or "kk-kz" or "kk_kz" => Language.Kazakh,
        "sr" or "sr-rs" or "sr_rs" => Language.Serbian,
        _ => Language.English
    };

    /// <summary>Interface language from the OS culture (for the first start).</summary>
    public static Language DetectFromSystem() =>
        FromCode(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
        {
            "ru" => "ru",
            "de" => "de",
            "el" => "el",
            "es" => "es",
            "fr" => "fr",
            "it" => "it",
            "kk" => "kk",
            "sr" => "sr",
            _ => "en"
        });
}

/// <summary>
/// Runtime translation catalog. The key is the original Russian string:
/// when a translation is missing the key itself is shown, so forgotten strings stay readable.
/// </summary>
public sealed class Localizer : INotifyPropertyChanged
{
    private static readonly Lazy<Localizer> LazyInstance = new(() => new Localizer());

    private readonly Dictionary<Language, Dictionary<string, string>> _tables = new();
    /// <summary>Translation objects bound by windows (strong references — there are few).</summary>
    private readonly Dictionary<string, LocalizedString> _liveStrings = new(StringComparer.Ordinal);

    private Localizer()
    {
        foreach (var language in LanguageInfo.All)
        {
            _tables[language] = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        foreach (var (ru, en, de, el, es, fr, it, kk, sr) in StringCatalog.Entries)
        {
            _tables[Language.Russian][ru] = ru;
            _tables[Language.English][ru] = en;
            _tables[Language.German][ru] = string.IsNullOrWhiteSpace(de) ? en : de;
            _tables[Language.Greek][ru] = string.IsNullOrWhiteSpace(el) ? en : el;
            _tables[Language.Spanish][ru] = string.IsNullOrWhiteSpace(es) ? en : es;
            _tables[Language.French][ru] = string.IsNullOrWhiteSpace(fr) ? en : fr;
            _tables[Language.Italian][ru] = string.IsNullOrWhiteSpace(it) ? en : it;
            _tables[Language.Kazakh][ru] = string.IsNullOrWhiteSpace(kk) ? en : kk;
            _tables[Language.Serbian][ru] = string.IsNullOrWhiteSpace(sr) ? en : sr;
        }
    }

    /// <summary>Global catalog instance.</summary>
    public static Localizer Instance => LazyInstance.Value;

    public Language Language { get; private set; } = Language.English;

    /// <summary>Translation by key. XAML binding like <c>{Binding [key], Source=Localizer}</c>.</summary>
    public string this[string key] => Translate(key);

    /// <summary>Language change event (for code that rebuilds texts manually).</summary>
    public event EventHandler? LanguageChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Changes the interface language and notifies the bindings.</summary>
    public void SetLanguage(Language language)
    {
        if (Language == language)
        {
            return;
        }

        Language = language;
        CultureInfo.CurrentUICulture = new CultureInfo(language.Code());
        CultureInfo.CurrentCulture = new CultureInfo(language.Code());

        // {"Item[]"} — the standard indexer change notification;
        // null — "re-read every binding", for elements without an indexer.
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

        // Refresh all {loc:Tr ...} bindings created by XAML.
        foreach (var localized in _liveStrings.Values)
        {
            localized.Refresh();
        }

        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Returns a translation object for an XAML binding (one per key).</summary>
    public LocalizedString For(string key)
    {
        if (_liveStrings.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var localized = new LocalizedString(this, key);
        _liveStrings[key] = localized;
        return localized;
    }

    /// <summary>Translates a string and substitutes the arguments.</summary>
    public string Translate(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return string.Empty;
        }

        if (_tables[Language].TryGetValue(key, out var text))
        {
            return text;
        }

        // Fallback: English, then the key itself (Russian text).
        return _tables[Language.English].TryGetValue(key, out var english) ? english : key;
    }

    /// <summary>Translated formatting: a template string with argument substitution.</summary>
    public string Format(string key, params object?[] arguments)
    {
        var template = Translate(key);
        if (arguments.Length == 0)
        {
            return template;
        }

        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, arguments);
        }
        catch (FormatException)
        {
            return template;
        }
    }
}

/// <summary>
/// A translated string as a binding object: the XAML extension <c>{loc:Tr 'text'}</c> creates
/// such an object and binds to its <see cref="Value"/> property.
/// </summary>
/// <remarks>
/// The indexer cannot be used directly: in Avalonia binding paths characters like {, } and
/// commas break parsing. So a small object with an ordinary property is created per key, and
/// the catalog notifies it about a language change through weak references (no leaks).
/// </remarks>
public sealed class LocalizedString : INotifyPropertyChanged
{
    private readonly Localizer _owner;

    internal LocalizedString(Localizer owner, string key)
    {
        _owner = owner;
        Key = key;
    }

    /// <summary>Original Russian key string.</summary>
    public string Key { get; }

    /// <summary>Current translation.</summary>
    public string Value => _owner.Translate(Key);

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Refresh() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));

    public override string ToString() => Value;
}

/// <summary>Shortcut for accessing translations from code: <c>Loc.T("Добавить")</c>.</summary>
public static class Loc
{
    public static Localizer Current => Localizer.Instance;

    public static Language Language => Localizer.Instance.Language;

    /// <summary>Translates a string.</summary>
    public static string T(string key) => Localizer.Instance.Translate(key);

    /// <summary>Translates a string with argument substitution.</summary>
    public static string T(string key, params object?[] arguments) => Localizer.Instance.Format(key, arguments);
}
