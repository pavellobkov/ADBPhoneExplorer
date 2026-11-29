namespace ADBPhoneExplorer.Core.Adb;

/// <summary>
/// Rules for choosing the phone to connect to.
/// </summary>
/// <remarks>
/// adb keeps a TCP device in its list for a while after the phone lost Wi-Fi, and the settings may
/// still point at the previous phone. The rules below keep the explicitly chosen phone in front of
/// a stale entry from the settings.
/// </remarks>
internal static class AdbDeviceChoice
{
    /// <summary>
    /// The address used for the Wi-Fi connection: "host:port" taken from the chosen phone, or the
    /// host and port from the settings.
    /// </summary>
    public static (string Host, int Port) ResolveWifiTarget(string? requestedSerial, string host, int port)
    {
        if (requestedSerial is { } serial && serial.Contains(':', StringComparison.Ordinal))
        {
            var separator = serial.LastIndexOf(':');
            if (separator > 0 && int.TryParse(serial[(separator + 1)..], out var parsed) && parsed > 0)
            {
                return (serial[..separator], parsed);
            }
        }

        return (host, port);
    }

    /// <summary>Serials that are worth looking up, in order of preference.</summary>
    public static IEnumerable<string> PreferredSerials(string? requestedSerial, (string Host, int Port)? wifiTarget)
    {
        if (wifiTarget is { } target)
        {
            yield return $"{target.Host}:{target.Port}";
        }

        if (!string.IsNullOrWhiteSpace(requestedSerial))
        {
            yield return requestedSerial;
        }
    }
}
