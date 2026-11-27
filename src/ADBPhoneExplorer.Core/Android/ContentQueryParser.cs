using System.Text;

namespace ADBPhoneExplorer.Core.Android;

/// <summary>
/// Разбор вывода команды <c>adb shell content query</c>.
/// </summary>
/// <remarks>
/// Формат строки, который печатает AOSP-утилита <c>content</c>:
/// <code>
/// Row: 0 _id=1, display_name=John Doe, account_type=com.google
/// Row: 1 _id=2, display_name=NULL
/// </code>
/// Особенности, которые обязательно нужно учитывать:
/// <list type="bullet">
/// <item>разделитель значений — <c>", "</c>, но само значение тоже может содержать запятую
/// (например «Doe, Jr.»), поэтому «наивный» Split ломается;</item>
/// <item>NULL печатается словом <c>NULL</c>;</item>
/// <item>многострочные значения (заметки) дают строки, которые не начинаются с <c>Row:</c>;</item>
/// <item>CRLF в конце строк (shell на устройстве — pty).</item>
/// </list>
/// </remarks>
public static class ContentQueryParser
{
    private const string RowPrefix = "Row:";

    /// <summary>Разбирает вывод <c>content query</c> без знания projection (ключи угадываются по тексту).</summary>
    public static List<ContentRow> Parse(string output) => Parse(output, null);

    /// <summary>
    /// Разбирает вывод <c>content query</c>. Если передано <paramref name="projection"/>,
    /// разбор идёт по известным именам колонок и получается точным даже для значений с запятыми.
    /// </summary>
    public static List<ContentRow> Parse(string? output, IReadOnlyList<string>? projection)
    {
        var rows = new List<ContentRow>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return rows;
        }

        // ВАЖНО: утилита content печатает значение «как есть», поэтому значение с переводом
        // строки (адрес, заметка) разрывает строку вывода. При этом остаток колонок
        // оказывается на следующих физических строках:
        //   Row: 3 _id=690231, ..., data1=Nicou Pattichi 3071
        //   Limassol
        //   Σλοβακια, data2=2, data3=NULL
        // Поэтому сначала собираем «тело» строки из всех физических строк до следующего Row:.
        var bodies = new List<string>();
        var buffer = new StringBuilder();

        foreach (var rawLine in output.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (rawLine.TrimStart().StartsWith(RowPrefix, StringComparison.Ordinal))
            {
                if (buffer.Length > 0)
                {
                    bodies.Add(buffer.ToString());
                }

                buffer.Clear();
                buffer.Append(ExtractRowBody(rawLine));
                continue;
            }

            if (buffer.Length == 0)
            {
                // Строки до первого Row: — предупреждения или мусор, пропускаем.
                continue;
            }

            buffer.Append('\n').Append(rawLine);
        }

        if (buffer.Length > 0)
        {
            bodies.Add(buffer.ToString());
        }

        foreach (var body in bodies)
        {
            var row = new ContentRow();
            if (projection is { Count: > 0 })
            {
                ParseWithProjection(body, projection, row);
            }
            else
            {
                ParseAuto(body, row);
            }

            rows.Add(row);
        }

        return rows;
    }

    /// <summary>Находит «тело» строки после "Row: N ".</summary>
    private static string ExtractRowBody(string line)
    {
        var trimmed = line.TrimStart();
        var index = trimmed.IndexOf(' ');
        if (index < 0)
        {
            return string.Empty;
        }

        // Пропускаем номер строки: "Row: 0 " → остаток.
        var rest = trimmed[(index + 1)..].TrimStart();
        var spaceIndex = rest.IndexOf(' ');
        if (spaceIndex < 0)
        {
            return rest;
        }

        // Если после номера идёт сразу "key=value" — отделяем номер.
        var beforeSpace = rest[..spaceIndex];
        if (beforeSpace.All(char.IsDigit))
        {
            return rest[(spaceIndex + 1)..];
        }

        return rest;
    }

    private static void ParseWithProjection(string body, IReadOnlyList<string> projection, ContentRow row)
    {
        var position = 0;
        for (var i = 0; i < projection.Count; i++)
        {
            var key = projection[i];
            var prefix = key + "=";
            if (position < body.Length && body.AsSpan(position).StartsWith(prefix.AsSpan(), StringComparison.Ordinal))
            {
                position += prefix.Length;
            }
            else
            {
                var found = body.IndexOf(prefix, position, StringComparison.Ordinal);
                if (found < 0)
                {
                    // Колонки нет в выводе провайдера: фиксируем null и продолжаем,
                    // чтобы у строки были все ключи projection.
                    row[key] = null;
                    continue;
                }

                position = found + prefix.Length;
            }

            string value;
            if (i == projection.Count - 1)
            {
                value = body[position..];
                position = body.Length;
            }
            else
            {
                var next = FindNextColumn(body, position, projection, i + 1);
                if (next < 0)
                {
                    value = body[position..];
                    position = body.Length;
                }
                else
                {
                    value = body[position..next];
                    position = next;
                }
            }

            row[key] = Decode(value);
        }
    }

    /// <summary>Ищет позицию, с которой начинается одна из оставшихся колонок ("key="), отделённая «, ».</summary>
    private static int FindNextColumn(string body, int from, IReadOnlyList<string> projection, int fromColumnIndex)
    {
        var best = -1;
        for (var i = fromColumnIndex; i < projection.Count; i++)
        {
            var needle = ", " + projection[i] + "=";
            var found = body.IndexOf(needle, from, StringComparison.Ordinal);
            if (found >= 0 && (best < 0 || found < best))
            {
                best = found;
                break; // колонки идут по порядку projection — первое совпадение и есть нужное
            }
        }

        return best;
    }

    /// <summary>
    /// Разбор строки без знания projection: ключом считается токен вида <c>name=</c>,
    /// который стоит либо в начале строки, либо сразу после разделителя «, ».
    /// Все остальные запятые принадлежат значению.
    /// </summary>
    private static void ParseAuto(string body, ContentRow row)
    {
        var position = 0;
        while (position < body.Length)
        {
            if (position > 0)
            {
                // Пропускаем разделитель «, » перед следующим ключом.
                if (position + 1 < body.Length && body[position] == ',' && body[position + 1] == ' ')
                {
                    position += 2;
                }
                else if (body[position] == ',')
                {
                    position += 1;
                }
            }

            var eq = body.IndexOf('=', position);
            if (eq < 0)
            {
                break;
            }

            var key = body[position..eq];
            if (!IsKeyLike(key))
            {
                // Это не имя колонки — значит запятая была частью значения;
                // продолжаем поиск следующего «, ключ=» в остатке строки.
                var next = FindNextAutoKey(body, eq);
                if (next < 0)
                {
                    break;
                }

                position = next;
                continue;
            }

            var valueStart = eq + 1;
            var nextKey = FindNextAutoKey(body, valueStart);
            string value;
            if (nextKey < 0)
            {
                value = body[valueStart..];
                position = body.Length;
            }
            else
            {
                value = body[valueStart..nextKey];
                position = nextKey;
            }

            row[key] = Decode(value);
        }
    }

    private static int FindNextAutoKey(string body, int from)
    {
        var search = from;
        while (true)
        {
            var comma = body.IndexOf(", ", search, StringComparison.Ordinal);
            if (comma < 0)
            {
                return -1;
            }

            var after = comma + 2;
            var eq = body.IndexOf('=', after);
            if (eq < 0)
            {
                return -1;
            }

            var candidate = body[after..eq];
            if (IsKeyLike(candidate))
            {
                return comma;
            }

            search = after;
        }
    }

    private static bool IsKeyLike(string candidate)
    {
        if (candidate.Length == 0 || candidate.Length > 48)
        {
            return false;
        }

        foreach (var c in candidate)
        {
            if (!char.IsLetterOrDigit(c) && c != '_')
            {
                return false;
            }
        }

        return !char.IsDigit(candidate[0]);
    }

    private static string? Decode(string raw)
    {
        var value = raw;
        // "значение" может заканчиваться на ", " перед отрезанным следующим ключом — уже учтено.
        if (value.EndsWith(", ", StringComparison.Ordinal) && value.Length > 2)
        {
            value = value[..^2];
        }

        if (value.Equals("NULL", StringComparison.Ordinal))
        {
            return null;
        }

        return value;
    }

    /// <summary>Декодирует строку вывода adb shell (внутри pty переводы строк могут быть с CR).</summary>
    public static string Normalize(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', ' ').Trim();
}

/// <summary>Одна строка результата <c>content query</c> — набор «колонка → значение».</summary>
public sealed class ContentRow : Dictionary<string, string?>
{
    public ContentRow()
        : base(StringComparer.Ordinal)
    {
    }

    public string? Get(string key) => TryGetValue(key, out var value) ? value : null;

    public long? GetLong(string key)
    {
        var raw = Get(key);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return long.TryParse(raw.Trim(), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var result)
            ? result
            : null;
    }

    public int? GetInt(string key)
    {
        var value = GetLong(key);
        return value is null ? null : (int)value.Value;
    }

    public bool GetBool(string key) => GetInt(key) is > 0;

    /// <summary>Диагностический дамп строки.</summary>
    public string Debug()
    {
        var sb = new StringBuilder();
        foreach (var pair in this)
        {
            sb.Append(pair.Key).Append('=').Append(pair.Value ?? "<null>").Append("; ");
        }

        return sb.ToString();
    }
}
