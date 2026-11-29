using System.Globalization;
using System.Text;

namespace ADBPhoneExplorer.Core.Simulation;

/// <summary>
/// Minimal parser for the SQL-like conditions accepted by <c>content --where</c>.
/// Supports comparisons (=, !=, &lt;&gt;, &lt;, &lt;=, &gt;, &gt;=), LIKE, IS NULL,
/// IN lists, AND/OR and parentheses.
/// </summary>
internal sealed class WhereClause
{
    private readonly Func<IReadOnlyDictionary<string, object?>, bool> _predicate;

    private WhereClause(Func<IReadOnlyDictionary<string, object?>, bool> predicate)
    {
        _predicate = predicate;
    }

    public bool Matches(IReadOnlyDictionary<string, object?> row) => _predicate(row);

    public static WhereClause? Parse(string? where)
    {
        if (string.IsNullOrWhiteSpace(where))
        {
            return null;
        }

        var tokens = Tokenize(where);
        var index = 0;
        var predicate = ParseOr(tokens, ref index);
        return new WhereClause(predicate);
    }

    private static List<string> Tokenize(string text)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            if (c == '(' || c == ')' || c == ',')
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }

                tokens.Add(c.ToString());
                continue;
            }

            if (c == '\'' || c == '"')
            {
                var quote = c;
                current.Append(c);
                i++;
                while (i < text.Length)
                {
                    current.Append(text[i]);
                    if (text[i] == quote)
                    {
                        // '' inside a string is an escaped quote.
                        if (i + 1 < text.Length && text[i + 1] == quote)
                        {
                            current.Append(text[i + 1]);
                            i += 2;
                            continue;
                        }

                        break;
                    }

                    i++;
                }

                tokens.Add(current.ToString());
                current.Clear();
                continue;
            }

            if (c == '<' || c == '>' || c == '=')
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }

                var op = c.ToString();
                if (i + 1 < text.Length && (text[i + 1] == '=' || (c == '<' && text[i + 1] == '>')))
                {
                    op += text[i + 1];
                    i++;
                }

                tokens.Add(op);
                continue;
            }

            if (c == '!')
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }

                var op = "!=";
                if (i + 1 < text.Length && text[i + 1] == '=')
                {
                    i++;
                }

                tokens.Add(op);
                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    private static Func<IReadOnlyDictionary<string, object?>, bool> ParseOr(List<string> tokens, ref int index)
    {
        var left = ParseAnd(tokens, ref index);

        while (index < tokens.Count && tokens[index].Equals("OR", StringComparison.OrdinalIgnoreCase))
        {
            index++;
            var right = ParseAnd(tokens, ref index);
            var l = left;
            left = row => l(row) || right(row);
        }

        return left;
    }

    private static Func<IReadOnlyDictionary<string, object?>, bool> ParseAnd(List<string> tokens, ref int index)
    {
        var left = ParseFactor(tokens, ref index);

        while (index < tokens.Count && tokens[index].Equals("AND", StringComparison.OrdinalIgnoreCase))
        {
            index++;
            var right = ParseFactor(tokens, ref index);
            var l = left;
            left = row => l(row) && right(row);
        }

        return left;
    }

    private static Func<IReadOnlyDictionary<string, object?>, bool> ParseFactor(List<string> tokens, ref int index)
    {
        if (index >= tokens.Count)
        {
            return _ => true;
        }

        if (tokens[index] == "(")
        {
            index++;
            var inner = ParseOr(tokens, ref index);
            if (index < tokens.Count && tokens[index] == ")")
            {
                index++;
            }

            return inner;
        }

        if (index >= tokens.Count)
        {
            return _ => true;
        }

        var column = tokens[index++];
        if (index >= tokens.Count)
        {
            return _ => true;
        }

        var op = tokens[index++].ToUpperInvariant();

        if (op is "IS")
        {
            var negate = false;
            if (index < tokens.Count && tokens[index].Equals("NOT", StringComparison.OrdinalIgnoreCase))
            {
                negate = true;
                index++;
            }

            if (index < tokens.Count && tokens[index].Equals("NULL", StringComparison.OrdinalIgnoreCase))
            {
                index++;
            }

            return row =>
            {
                var isNull = !row.TryGetValue(column, out var value) || value is null;
                return negate ? !isNull : isNull;
            };
        }

        if (op is "NOT")
        {
            // NOT LIKE
            if (index < tokens.Count)
            {
                index++; // LIKE
            }

            var patternValue = index < tokens.Count ? tokens[index++] : string.Empty;
            var pattern = Unquote(patternValue);
            var matcher = BuildLike(pattern);
            return row => !matcher(AsString(row, column));
        }

        if (op is "IN" || (op is "NOT" && index < tokens.Count &&
                           tokens[index].Equals("IN", StringComparison.OrdinalIgnoreCase)))
        {
            var negateIn = op is "NOT";
            if (negateIn)
            {
                index++; // IN
            }

            var values = new List<string>();
            if (index < tokens.Count && tokens[index] == "(")
            {
                index++;
                while (index < tokens.Count && tokens[index] != ")")
                {
                    if (tokens[index] == ",")
                    {
                        index++;
                        continue;
                    }

                    values.Add(Unquote(tokens[index]));
                    index++;
                }

                if (index < tokens.Count && tokens[index] == ")")
                {
                    index++;
                }
            }

            return negateIn
                ? row => !values.Any(value => Compare(row, column, "=", value))
                : row => values.Any(value => Compare(row, column, "=", value));
        }

        if (op == "LIKE")
        {
            var patternValue = index < tokens.Count ? tokens[index++] : string.Empty;
            var matcher = BuildLike(Unquote(patternValue));
            return row => matcher(AsString(row, column));
        }

        var rawValue = index < tokens.Count ? tokens[index++] : string.Empty;
        var compareValue = Unquote(rawValue);

        return row => Compare(row, column, op, compareValue);
    }

    private static string AsString(IReadOnlyDictionary<string, object?> row, string column) =>
        row.TryGetValue(column, out var value) ? Format(value) : string.Empty;

    private static bool Compare(IReadOnlyDictionary<string, object?> row, string column, string op, string value)
    {
        row.TryGetValue(column, out var raw);

        if (raw is null)
        {
            return op is "=" or "==" && value.Equals("NULL", StringComparison.OrdinalIgnoreCase);
        }

        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var targetLong) &&
            raw is long or int or bool)
        {
            var actual = raw switch
            {
                bool b => b ? 1L : 0L,
                int i => i,
                long l => l,
                _ => 0L
            };

            return op switch
            {
                "=" or "==" => actual == targetLong,
                "!=" or "<>" => actual != targetLong,
                ">" => actual > targetLong,
                "<" => actual < targetLong,
                ">=" => actual >= targetLong,
                "<=" => actual <= targetLong,
                _ => false
            };
        }

        var actualText = Format(raw);
        var comparison = string.Compare(actualText, value, StringComparison.OrdinalIgnoreCase);
        return op switch
        {
            "=" or "==" => comparison == 0,
            "!=" or "<>" => comparison != 0,
            ">" => comparison > 0,
            "<" => comparison < 0,
            ">=" => comparison >= 0,
            "<=" => comparison <= 0,
            _ => false
        };
    }

    private static Func<string, bool> BuildLike(string pattern)
    {
        var regex = new StringBuilder("^");
        foreach (var c in pattern)
        {
            switch (c)
            {
                case '%':
                    regex.Append(".*");
                    break;
                case '_':
                    regex.Append('.');
                    break;
                default:
                    regex.Append(System.Text.RegularExpressions.Regex.Escape(c.ToString()));
                    break;
            }
        }

        regex.Append('$');
        var compiled = new System.Text.RegularExpressions.Regex(
            regex.ToString(),
            System.Text.RegularExpressions.RegexOptions.IgnoreCase |
            System.Text.RegularExpressions.RegexOptions.Singleline);

        return value => compiled.IsMatch(value);
    }

    private static string Unquote(string token)
    {
        if (token.Length >= 2 &&
            ((token[0] == '\'' && token[^1] == '\'') || (token[0] == '"' && token[^1] == '"')))
        {
            var quote = token[0];
            return token[1..^1].Replace(new string(quote, 2), quote.ToString());
        }

        return token;
    }

    internal static string Format(object? value) => value switch
    {
        null => "NULL",
        bool b => b ? "1" : "0",
        double d => d.ToString("0.###", CultureInfo.InvariantCulture),
        float f => f.ToString("0.###", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };
}
