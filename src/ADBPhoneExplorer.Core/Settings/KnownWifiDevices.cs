namespace ADBPhoneExplorer.Core.Settings;

/// <summary>Helper for the list of Wi-Fi phones remembered in the settings.</summary>
public static class KnownWifiDevices
{
    /// <summary>Maximum number of remembered addresses.</summary>
    public const int Limit = 10;

    /// <summary>Splits the stored string into "host:port" addresses.</summary>
    public static IReadOnlyList<string> Parse(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? Array.Empty<string>()
            : value
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(address => address.Contains(':', StringComparison.Ordinal))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

    /// <summary>Adds an address to the stored list (the newest first, no duplicates).</summary>
    public static string Add(string? value, string address)
    {
        if (string.IsNullOrWhiteSpace(address) || !address.Contains(':', StringComparison.Ordinal))
        {
            return value ?? string.Empty;
        }

        var addresses = new List<string> { address.Trim() };
        addresses.AddRange(Parse(value).Where(item => !string.Equals(item, address.Trim(), StringComparison.OrdinalIgnoreCase)));

        return string.Join(',', addresses.Take(Limit));
    }
}
