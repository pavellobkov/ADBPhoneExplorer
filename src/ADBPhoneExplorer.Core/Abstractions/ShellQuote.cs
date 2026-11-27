using System.Globalization;
using System.Text;

namespace ADBPhoneExplorer.Core.Abstractions;

/// <summary>
/// Экранирование аргументов для <c>/system/bin/sh</c> (mksh), в котором adbd выполняет
/// присланную команду. Каждый аргумент оборачивается в одинарные кавычки,
/// внутренние одинарные кавычки заменяются на последовательность <c>'\''</c>.
/// </summary>
public static class ShellQuote
{
    private static readonly char[] SafeChars =
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-./:=@,+".ToCharArray();

    private static readonly HashSet<char> Safe = new(SafeChars);

    /// <summary>Всегда экранирует значение.</summary>
    public static string Quote(string? value)
    {
        if (value is null)
        {
            return "''";
        }

        return "'" + value.Replace("'", "'\\''") + "'";
    }

    /// <summary>Экранирует, только если это необходимо (команда получается читаемее).</summary>
    public static string QuoteIfNeeded(string? value)
    {
        if (value is null)
        {
            return "''";
        }

        if (value.Length == 0)
        {
            return "''";
        }

        var needQuote = value.Any(c => !Safe.Contains(c));
        return needQuote ? Quote(value) : value;
    }

    /// <summary>Собирает команду из имени программы и аргументов.</summary>
    public static string Build(string program, params string?[] arguments)
    {
        var sb = new StringBuilder(program);
        foreach (var argument in arguments)
        {
            if (argument is null)
            {
                continue;
            }

            sb.Append(' ').Append(QuoteIfNeeded(argument));
        }

        return sb.ToString();
    }

    /// <summary>Экранирует строку для использования внутри <c>--where</c> как SQL-литерал.</summary>
    public static string SqlString(string? value) =>
        value is null ? "NULL" : "'" + value.Replace("'", "''") + "'";

    /// <summary>
    /// Проверяет, что готовая shell-команда не превышает безопасную длину.
    /// Старый ADB-протокол отправляет команду в 1024-байтном запросе, поэтому длинные
    /// значения (например, заметки) стоит резать на части.
    /// </summary>
    public const int MaxSafeCommandLength = 1024;

    public static bool IsTooLong(string command) =>
        Encoding.UTF8.GetByteCount(command) >= MaxSafeCommandLength;

    /// <summary>Разбивает строку на куски, не разрывая UTF-8 символы.</summary>
    public static IReadOnlyList<string> SplitForCommandLimit(string value, int budgetBytes)
    {
        if (Encoding.UTF8.GetByteCount(value) <= budgetBytes)
        {
            return new[] { value };
        }

        var result = new List<string>();
        var current = new StringBuilder();
        var size = 0;

        foreach (var rune in value.EnumerateRunes())
        {
            var bytes = rune.Utf8SequenceLength;
            if (size + bytes > budgetBytes && current.Length > 0)
            {
                result.Add(current.ToString());
                current.Clear();
                size = 0;
            }

            current.Append(rune.ToString());
            size += bytes;
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }

    /// <summary>
    /// Проверяет, есть ли в команде <c>--bind</c> со значением, содержащим двоеточие.
    /// Утилита <c>content</c> на части прошивок (например, Samsung) в этом случае падает
    /// с «usage: content insert/update»: значение режется по всем двоеточиям.
    /// </summary>
    public static bool HasBindValueWithColon(string command)
    {
        if (command.IndexOf("--bind", StringComparison.Ordinal) < 0)
        {
            return false;
        }

        foreach (var token in command.Split(' '))
        {
            // Аргумент bind имеет вид 'колонка:тип:значение'.
            var candidate = token.Trim('\'');
            if (candidate.Length == 0)
            {
                continue;
            }

            var first = candidate.IndexOf(':');
            if (first <= 0)
            {
                continue;
            }

            var second = candidate.IndexOf(':', first + 1);
            if (second < 0)
            {
                continue;
            }

            // Всё после второго двоеточия — значение; если там снова двоеточие, будут проблемы.
            if (candidate.IndexOf(':', second + 1) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    internal static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);

    internal static string Invariant(bool value) => value ? "true" : "false";
}
