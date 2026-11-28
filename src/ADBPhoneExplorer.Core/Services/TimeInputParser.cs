namespace ADBPhoneExplorer.Core.Services;

/// <summary>
/// Parsing time entered from the keyboard in the event dialog:
/// «09:30», «9.30», «930», «9».
/// </summary>
public static class TimeInputParser
{
    /// <summary>Parses text into a time of day. Returns <c>false</c> for invalid input.</summary>
    public static bool TryParse(string? text, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim().Replace('.', ':');
        var parts = value.Split(':', StringSplitOptions.TrimEntries);
        int hours;
        int minutes;

        if (parts.Length == 1)
        {
            // «930» → 9:30, «9» → 9:00
            var digits = parts[0];
            if (digits.Length is 3 or 4 && int.TryParse(digits, out var compact))
            {
                hours = compact / 100;
                minutes = compact % 100;
            }
            else if (int.TryParse(digits, out var single))
            {
                hours = single;
                minutes = 0;
            }
            else
            {
                return false;
            }
        }
        else if (parts.Length == 2
                 && int.TryParse(parts[0], out hours)
                 && int.TryParse(parts[1], out minutes))
        {
            // parsed above
        }
        else
        {
            return false;
        }

        if (hours is < 0 or > 23 || minutes is < 0 or > 59)
        {
            return false;
        }

        time = new TimeSpan(hours, minutes, 0);
        return true;
    }
}
