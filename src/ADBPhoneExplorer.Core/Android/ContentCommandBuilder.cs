using System.Globalization;
using System.Text;
using ADBPhoneExplorer.Core.Abstractions;

namespace ADBPhoneExplorer.Core.Android;

/// <summary>
/// Значение для <c>--bind COLUMN:TYPE:VALUE</c> утилиты <c>content</c>.
/// Типы: <c>s</c> — строка, <c>i</c> — int, <c>l</c> — long, <c>f</c>/<c>d</c> — число с плавающей точкой,
/// <c>b</c> — boolean, <c>null</c> — SQL NULL.
/// </summary>
public readonly record struct ContentValue(string Type, string? Value)
{
    public static ContentValue Str(string value) => new("s", value);

    public static ContentValue Int(long value) => new("i", value.ToString(CultureInfo.InvariantCulture));

    public static ContentValue Long(long value) => new("l", value.ToString(CultureInfo.InvariantCulture));

    public static ContentValue Bool(bool value) => new("b", value ? "true" : "false");

    public static ContentValue Null => new("null", null);

    public bool IsNull => string.Equals(Type, "null", StringComparison.OrdinalIgnoreCase);

    /// <summary>Готовый аргумент <c>--bind</c> в виде <c>column:type:value</c>.</summary>
    public string ToBindArgument(string column) =>
        IsNull ? $"{column}:null" : $"{column}:{Type}:{Value}";
}

/// <summary>
/// Строит shell-команды утилиты <c>content</c> для работы с провайдером контактов.
/// </summary>
public static class ContentCommandBuilder
{
    /// <summary>
    /// <c>content query --uri ... [--projection a:b:c] [--where ...] [--sort ...]</c>
    /// </summary>
    public static string Query(
        string uri,
        IEnumerable<string>? projection = null,
        string? where = null,
        string? sort = null)
    {
        var sb = new StringBuilder("content query --uri ");
        sb.Append(ShellQuote.QuoteIfNeeded(uri));

        if (projection is not null)
        {
            var columns = projection.ToArray();
            if (columns.Length > 0)
            {
                sb.Append(" --projection ").Append(ShellQuote.QuoteIfNeeded(string.Join(':', columns)));
            }
        }

        if (!string.IsNullOrWhiteSpace(where))
        {
            sb.Append(" --where ").Append(ShellQuote.QuoteIfNeeded(where));
        }

        if (!string.IsNullOrWhiteSpace(sort))
        {
            sb.Append(" --sort ").Append(ShellQuote.QuoteIfNeeded(sort));
        }

        return sb.ToString();
    }

    /// <summary><c>content insert --uri ... --bind c:t:v ...</c></summary>
    public static string Insert(string uri, IReadOnlyDictionary<string, ContentValue> values)
    {
        var sb = new StringBuilder("content insert --uri ");
        sb.Append(ShellQuote.QuoteIfNeeded(uri));

        foreach (var pair in values)
        {
            sb.Append(" --bind ").Append(ShellQuote.QuoteIfNeeded(pair.Value.ToBindArgument(pair.Key)));
        }

        return sb.ToString();
    }

    /// <summary><c>content update --uri ... --bind ... --where ...</c></summary>
    public static string Update(
        string uri,
        IReadOnlyDictionary<string, ContentValue> values,
        string where)
    {
        if (string.IsNullOrWhiteSpace(where))
        {
            throw new ArgumentException("Для update обязательно условие --where", nameof(where));
        }

        var sb = new StringBuilder("content update --uri ");
        sb.Append(ShellQuote.QuoteIfNeeded(uri));

        foreach (var pair in values)
        {
            sb.Append(" --bind ").Append(ShellQuote.QuoteIfNeeded(pair.Value.ToBindArgument(pair.Key)));
        }

        sb.Append(" --where ").Append(ShellQuote.QuoteIfNeeded(where));
        return sb.ToString();
    }

    /// <summary><c>content delete --uri ... --where ...</c></summary>
    public static string Delete(string uri, string where)
    {
        if (string.IsNullOrWhiteSpace(where))
        {
            throw new ArgumentException("Для delete обязательно условие --where", nameof(where));
        }

        var sb = new StringBuilder("content delete --uri ");
        sb.Append(ShellQuote.QuoteIfNeeded(uri));
        sb.Append(" --where ").Append(ShellQuote.QuoteIfNeeded(where));
        return sb.ToString();
    }

    /// <summary>Условие «строка с указанным _id».</summary>
    public static string WhereId(long id) => "_id=" + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>Условие «строки указанного raw-контакта».</summary>
    public static string WhereRawContact(long rawContactId) =>
        "raw_contact_id=" + rawContactId.ToString(CultureInfo.InvariantCulture);

    /// <summary>Условие «строки указанного raw-контакта и типа» (через стабильный mimetype_id).</summary>
    public static string WhereRawContactAndMimetype(long rawContactId, long mimetypeId) =>
        $"raw_contact_id={rawContactId.ToString(CultureInfo.InvariantCulture)} AND mimetype_id={mimetypeId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>URI конкретной строки таблицы <c>data</c>.</summary>
    public static string DataRowUri(long dataId) =>
        ContactsContract.DataUri + "/" + dataId.ToString(CultureInfo.InvariantCulture);

    /// <summary>URI конкретного raw-контакта.</summary>
    public static string RawContactUri(long rawContactId) =>
        ContactsContract.RawContactsUri + "/" + rawContactId.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Разбор ответа <c>content insert</c>: утилита печатает URI новой строки.</summary>
public static class ContentInsertResult
{
    /// <summary>
    /// Возвращает идентификатор вставленной строки из ответа вида
    /// <c>content://com.android.contacts/raw_contacts/17</c>. <c>null</c>, если разобрать не удалось.
    /// </summary>
    public static long? TryParseId(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.Trim();
            var index = trimmed.LastIndexOf('/');
            if (index < 0 || !trimmed.StartsWith("content://", StringComparison.Ordinal))
            {
                continue;
            }

            var tail = trimmed[(index + 1)..];
            if (long.TryParse(tail, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                return id;
            }
        }

        return null;
    }
}

/// <summary>Разбор ответов <c>content update</c>/<c>content delete</c> («Updated: 1», «Deleted: 2»).</summary>
public static class ContentAffectedRows
{
    public static int? TryParse(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.Trim();
            var colon = trimmed.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var head = trimmed[..colon].Trim();
            if (!head.Equals("Updated", StringComparison.OrdinalIgnoreCase) &&
                !head.Equals("Deleted", StringComparison.OrdinalIgnoreCase) &&
                !head.Equals("Inserted", StringComparison.OrdinalIgnoreCase) &&
                !head.Equals("Rows", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var tail = trimmed[(colon + 1)..].Trim();
            if (int.TryParse(tail, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
            {
                return count;
            }
        }

        return null;
    }
}
