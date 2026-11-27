using System.ComponentModel;
using System.Globalization;

namespace ADBPhoneExplorer.Core.Localization;

/// <summary>Язык интерфейса.</summary>
public enum Language
{
    /// <summary>Английский — язык по умолчанию.</summary>
    English = 0,

    Russian = 1,
    German = 2,
    Greek = 3
}

/// <summary>Сведения о поддерживаемых языках.</summary>
public static class LanguageInfo
{
    /// <summary>Все языки в порядке отображения.</summary>
    public static readonly Language[] All =
    {
        Language.English,
        Language.Russian,
        Language.German,
        Language.Greek
    };

    /// <summary>Код языка (для файлов настроек и настроек ОС).</summary>
    public static string Code(this Language language) => language switch
    {
        Language.Russian => "ru",
        Language.German => "de",
        Language.Greek => "el",
        _ => "en"
    };

    /// <summary>Название языка на нём самом — так его узнают пользователи.</summary>
    public static string NativeName(this Language language) => language switch
    {
        Language.Russian => "Русский",
        Language.German => "Deutsch",
        Language.Greek => "Ελληνικά",
        _ => "English"
    };

    /// <summary>Определяет язык по коду с запасным английским.</summary>
    public static Language FromCode(string? code) => code?.Trim().ToLowerInvariant() switch
    {
        "ru" or "ru-ru" or "ru_ru" => Language.Russian,
        "de" or "de-de" or "de_de" => Language.German,
        "el" or "el-gr" or "el_gr" => Language.Greek,
        _ => Language.English
    };

    /// <summary>Язык интерфейса из культуры ОС (для первого запуска).</summary>
    public static Language DetectFromSystem() =>
        FromCode(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
        {
            "ru" => "ru",
            "de" => "de",
            "el" => "el",
            _ => "en"
        });
}

/// <summary>
/// Каталог переводов во время выполнения. Ключом служит исходная русская строка:
/// если перевода нет, показывается она сама, поэтому любая забытая строка остаётся читаемой.
/// </summary>
public sealed class Localizer : INotifyPropertyChanged
{
    private static readonly Lazy<Localizer> LazyInstance = new(() => new Localizer());

    private readonly Dictionary<Language, Dictionary<string, string>> _tables = new();
    /// <summary>Объекты переводов, на которые привязаны окна (сильные ссылки — их немного).</summary>
    private readonly Dictionary<string, LocalizedString> _liveStrings = new(StringComparer.Ordinal);

    private Localizer()
    {
        foreach (var language in LanguageInfo.All)
        {
            _tables[language] = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        foreach (var (ru, en, de, el) in StringCatalog.Entries)
        {
            _tables[Language.Russian][ru] = ru;
            _tables[Language.English][ru] = en;
            _tables[Language.German][ru] = string.IsNullOrWhiteSpace(de) ? en : de;
            _tables[Language.Greek][ru] = string.IsNullOrWhiteSpace(el) ? en : el;
        }
    }

    /// <summary>Глобальный экземпляр каталога.</summary>
    public static Localizer Instance => LazyInstance.Value;

    public Language Language { get; private set; } = Language.English;

    /// <summary>Перевод по ключу. Привязка XAML вида <c>{Binding [ключ], Source=Localizer}</c>.</summary>
    public string this[string key] => Translate(key);

    /// <summary>Событие смены языка (для кода, которому нужно пересобрать тексты вручную).</summary>
    public event EventHandler? LanguageChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Меняет язык интерфейса и уведомляет привязки.</summary>
    public void SetLanguage(Language language)
    {
        if (Language == language)
        {
            return;
        }

        Language = language;
        CultureInfo.CurrentUICulture = new CultureInfo(language.Code());
        CultureInfo.CurrentCulture = new CultureInfo(language.Code());

        // {"Item[]"} — стандартное уведомление об изменении индексатора;
        // null — «перечитайте все привязки» на случай элементов без индексатора.
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

        // Обновляем все привязки {loc:Tr ...}, созданные XAML.
        foreach (var localized in _liveStrings.Values)
        {
            localized.Refresh();
        }

        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Возвращает объект перевода для привязки в XAML (по одному на ключ).</summary>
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

    /// <summary>Перевод строки с подстановкой аргументов.</summary>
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

        // Запасной вариант: английский, затем сам ключ (русский текст).
        return _tables[Language.English].TryGetValue(key, out var english) ? english : key;
    }

    /// <summary>Перевод с форматированием: строка-шаблон с подстановкой аргументов.</summary>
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
/// Переведённая строка как объект привязки: XAML-расширение <c>{loc:Tr 'текст'}</c> создаёт
/// такой объект и привязывается к его свойству <see cref="Value"/>.
/// </summary>
/// <remarks>
/// Индексатор напрямую использовать нельзя: в путях привязки Avalonia символы вроде «{», «}»
/// и запятых ломают разбор. Поэтому на каждый ключ создаётся маленький объект с обычным
/// свойством, а каталог уведомляет его о смене языка через слабые ссылки (без утечек).
/// </remarks>
public sealed class LocalizedString : INotifyPropertyChanged
{
    private readonly Localizer _owner;

    internal LocalizedString(Localizer owner, string key)
    {
        _owner = owner;
        Key = key;
    }

    /// <summary>Исходная русская строка-ключ.</summary>
    public string Key { get; }

    /// <summary>Текущий перевод.</summary>
    public string Value => _owner.Translate(Key);

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Refresh() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));

    public override string ToString() => Value;
}

/// <summary>Короткий доступ к переводам из кода: <c>Loc.T("Добавить")</c>.</summary>
public static class Loc
{
    public static Localizer Current => Localizer.Instance;

    public static Language Language => Localizer.Instance.Language;

    /// <summary>Перевод строки.</summary>
    public static string T(string key) => Localizer.Instance.Translate(key);

    /// <summary>Перевод строки с подстановкой аргументов.</summary>
    public static string T(string key, params object?[] arguments) => Localizer.Instance.Format(key, arguments);
}
