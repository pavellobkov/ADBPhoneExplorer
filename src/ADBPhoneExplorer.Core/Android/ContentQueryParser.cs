using System.Text;

namespace ADBPhoneExplorer.Core.Android;

/// <summary>
/// Parser of the <c>adb shell content query</c> output.
/// </summary>
/// <remarks>
/// Line format printed by the AOSP <c>content</c> tool:
/// <code>
/// Row: 0 _id=1, display_name=John Doe, account_type=com.google
/// Row: 1 _id=2, display_name=NULL
/// </code>
/// Details that must be handled:
/// <list type="bullet">
/// <item>the separator is <c>", "</c>, but a value itself may contain a comma
/// (e.g. "Doe, Jr."), so a naive Split breaks;</item>
/// <item>NULL is printed as the word <c>NULL</c>;</item>
/// <item>multiline values (notes) produce lines that do not start with <c>Row:</c>;</item>
/// <item>CRLF at the end of lines (the device shell is a pty).</item>
/// </list>
/// </remarks>
public static class ContentQueryParser
{
    private const string RowPrefix = "Row:";

    /// <summary>Parses <c>content query</c> output without a known projection (keys are detected from text).</summary>
    public static List<ContentRow> Parse(string output) => Parse(output, null);

    /// <summary>
    /// Parses <c>content query</c> output. When <paramref name="projection"/> is given the
    /// parser uses the known column names and is exact even for values with commas.
    /// </summary>
    public static List<ContentRow> Parse(string? output, IReadOnlyList<string>? projection)
    {
        var rows = new List<ContentRow>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return rows;
        }

        // IMPORTANT: the content tool prints values as-is, so a value with a newline
        // (address, note) breaks the output line. The remaining columns then appear on the
        // following physical lines:
        //   Row: 3 _id=690231, ..., data1=Nicou Pattichi 3071
        //   Limassol
        //   Σλοβακια, data2=2, data3=NULL
        // So the row body is first collected from all physical lines up to the next Row:.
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
                // Lines before the first Row: are warnings or noise — skip them.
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

    /// <summary>Finds the row body after "Row: N ".</summary>
    private static string ExtractRowBody(string line)
    {
        var trimmed = line.TrimStart();
        var index = trimmed.IndexOf(' ');
        if (index < 0)
        {
            return string.Empty;
        }

        // Skip the row number: "Row: 0 " → the rest.
        var rest = trimmed[(index + 1)..].TrimStart();
        var spaceIndex = rest.IndexOf(' ');
        if (spaceIndex < 0)
        {
            return rest;
        }

        // If "key=value" follows the number directly — split the number off.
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
                    // The column is missing from the provider output: record null and continue,
                    // so that the row has every projection key.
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

    /// <summary>Finds the position where one of the remaining columns ("key=") starts after "<c>, </c>".</summary>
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
                break; // columns follow the projection order — the first match is the one
            }
        }

        return best;
    }

    /// <summary>
    /// Parses a row without a known projection: a key is a token like <c>name=</c> placed either
    /// at the start of the line or right after the "<c>, </c>" separator.
    /// All other commas belong to the value.
    /// </summary>
    private static void ParseAuto(string body, ContentRow row)
    {
        var position = 0;
        while (position < body.Length)
        {
            if (position > 0)
            {
                // Skip the "<c>, </c>" separator before the next key.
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
                // Not a column name — so the comma was part of the value;
                // keep looking for the next ", key=" in the rest of the line.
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
        // The "value" may end with ", " before the cut next key — already handled.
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

    /// <summary>Decodes an adb shell output line (inside a pty newlines may carry CR).</summary>
    public static string Normalize(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', ' ').Trim();
}

/// <summary>One <c>content query</c> result row — a set of column → value pairs.</summary>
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

    /// <summary>Diagnostic dump of the row.</summary>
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
