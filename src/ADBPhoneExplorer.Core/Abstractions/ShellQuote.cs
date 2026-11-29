using System.Globalization;
using System.Text;

namespace ADBPhoneExplorer.Core.Abstractions;

/// <summary>
/// Argument escaping for <c>/system/bin/sh</c> (mksh), which adbd uses to run the
/// received command. Every argument is wrapped in single quotes, and inner single
/// quotes are replaced with the <c>'\''</c> sequence.
/// </summary>
public static class ShellQuote
{
    private static readonly char[] SafeChars =
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-./:=@,+".ToCharArray();

    private static readonly HashSet<char> Safe = new(SafeChars);

    /// <summary>Always quotes the value.</summary>
    public static string Quote(string? value)
    {
        if (value is null)
        {
            return "''";
        }

        return "'" + value.Replace("'", "'\\''") + "'";
    }

    /// <summary>Quotes only when necessary (keeps the command readable).</summary>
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

    /// <summary>Builds a command from a program name and its arguments.</summary>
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

    /// <summary>Quotes a string for use inside <c>--where</c> as an SQL literal.</summary>
    public static string SqlString(string? value) =>
        value is null ? "NULL" : "'" + value.Replace("'", "''") + "'";

    /// <summary>
    /// Checks that a ready shell command does not exceed the safe length.
    /// The legacy ADB protocol sends the command in a 1024-byte request, so long
    /// values (notes, for example) should be split into parts.
    /// </summary>
    public const int MaxSafeCommandLength = 1024;

    public static bool IsTooLong(string command) =>
        Encoding.UTF8.GetByteCount(command) >= MaxSafeCommandLength;

    /// <summary>Splits a string into chunks without breaking UTF-8 characters.</summary>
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
    /// Checks whether the command contains <c>--bind</c> with a value that includes a colon.
    /// On some firmware (Samsung, for example) the <c>content</c> tool then fails
    /// with "usage: content insert/update": the value is split at every colon.
    /// </summary>
    public static bool HasBindValueWithColon(string command)
    {
        if (command.IndexOf("--bind", StringComparison.Ordinal) < 0)
        {
            return false;
        }

        foreach (var token in command.Split(' '))
        {
            // A bind argument looks like 'column:type:value'.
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

            // Everything after the second colon is the value; another colon there means trouble.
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
