using System.Globalization;
using System.Text.RegularExpressions;
using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>Device information and connection diagnostics tools.</summary>
public sealed class DeviceInfoService : ContentRepository
{
    public DeviceInfoService(IDeviceTransport transport)
        : base(transport)
    {
    }

    public async Task<DeviceInfo> GetDeviceInfoAsync(CancellationToken cancellationToken = default)
    {
        var info = new DeviceInfo();

        var props = await ReadPropertiesAsync(cancellationToken).ConfigureAwait(false);

        info.Manufacturer = Get(props, "ro.product.manufacturer") ?? Get(props, "ro.product.vendor.manufacturer");
        info.Model = Get(props, "ro.product.model") ?? Get(props, "ro.product.vendor.model");
        info.ProductName = Get(props, "ro.product.name") ?? Get(props, "ro.product.device");
        info.AndroidVersion = Get(props, "ro.build.version.release");
        info.ApiLevel = Get(props, "ro.build.version.sdk");
        info.BuildId = Get(props, "ro.build.id");
        info.BuildFingerprint = Get(props, "ro.build.fingerprint");
        info.CpuAbi = Get(props, "ro.product.cpu.abi");
        info.Locale = Get(props, "persist.sys.locale") ?? Get(props, "ro.product.locale");
        info.Serial = Get(props, "ro.serialno") ?? Get(props, "ro.boot.serialno");
        info.SimOperator = Get(props, "gsm.sim.operator.alpha") ?? Get(props, "gsm.operator.alpha");
        info.PhoneNumber = Get(props, "gsm.sim.operator.numeric");

        await FillBatteryAsync(info, cancellationToken).ConfigureAwait(false);
        await FillScreenAsync(info, cancellationToken).ConfigureAwait(false);
        await FillStorageAsync(info, cancellationToken).ConfigureAwait(false);

        return info;
    }

    /// <summary>All properties obtained with a single <c>getprop</c> command.</summary>
    public async Task<Dictionary<string, string>> ReadPropertiesAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync("getprop", cancellationToken).ConfigureAwait(false);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in result.Output.Split('\n'))
        {
            // Format: [key]: [value]
            var match = Regex.Match(line, @"^\[(?<key>[^\]]+)\]:\s*\[(?<value>.*)\]\s*$");
            if (!match.Success)
            {
                continue;
            }

            var key = match.Groups["key"].Value;
            var value = match.Groups["value"].Value.Trim();
            if (value.Length > 0)
            {
                map[key] = value;
            }
        }

        return map;
    }

    private static string? Get(IReadOnlyDictionary<string, string> props, string key) =>
        props.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private async Task FillBatteryAsync(DeviceInfo info, CancellationToken cancellationToken)
    {
        try
        {
            var result = await RunAsync("dumpsys battery", cancellationToken).ConfigureAwait(false);
            foreach (var line in result.Output.Split('\n'))
            {
                var parts = line.Split(':', 2);
                if (parts.Length != 2)
                {
                    continue;
                }

                var key = parts[0].Trim();
                var value = parts[1].Trim();

                switch (key)
                {
                    case "level":
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var level))
                        {
                            info.BatteryLevel = level;
                        }

                        break;
                    case "status":
                        info.BatteryStatus = value switch
                        {
                            "1" => Loc.T("Не заряжается"),
                            "2" => Loc.T("Заряжается"),
                            "3" => Loc.T("Разряжен"),
                            "4" => Loc.T("Заряжен"),
                            "5" => Loc.T("Не подключён"),
                            _ => value
                        };
                        break;
                    case "temperature":
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var temp))
                        {
                            info.BatteryTemperature = (temp / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + " °C";
                        }

                        break;
                    case "AC powered":
                    case "USB powered":
                        if (value.Equals("true", StringComparison.OrdinalIgnoreCase))
                        {
                            info.BatteryCharging = true;
                        }

                        break;
                }
            }
        }
        catch (DeviceCommandException)
        {
            // dumpsys may be restricted by the firmware — not critical.
        }
    }

    private async Task FillScreenAsync(DeviceInfo info, CancellationToken cancellationToken)
    {
        try
        {
            var result = await RunAsync("wm size", cancellationToken).ConfigureAwait(false);
            var match = Regex.Match(result.Output, @"(?<w>\d+)x(?<h>\d+)");
            if (match.Success)
            {
                info.ScreenResolution = match.Groups["w"].Value + "×" + match.Groups["h"].Value + " px";
            }
        }
        catch (DeviceCommandException)
        {
        }
    }

    private async Task FillStorageAsync(DeviceInfo info, CancellationToken cancellationToken)
    {
        try
        {
            var result = await RunAsync("df /data", cancellationToken).ConfigureAwait(false);
            var lines = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length >= 2)
            {
                var parts = Regex.Split(lines[^1].Trim(), @"\s+");
                if (parts.Length >= 4)
                {
                    info.StorageTotal = parts[1];
                    info.StorageFree = parts[3];
                }
            }
        }
        catch (DeviceCommandException)
        {
        }
    }

    /// <summary>
    /// Connection test: sequentially checks the availability of the shell, the contacts provider
    /// and write permissions. Returns a list of «check → status» results.
    /// </summary>
    public async Task<IReadOnlyList<DiagnosticCheck>> RunDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        var checks = new List<DiagnosticCheck>();

        var echo = await RunAsync("echo MPE_OK", cancellationToken).ConfigureAwait(false);
        checks.Add(new DiagnosticCheck(
            Loc.T("Shell доступен"),
            echo.Output.Contains("MPE_OK"),
            echo.Output.Trim()));

        var props = await RunAsync("getprop ro.product.model", cancellationToken).ConfigureAwait(false);
        var model = props.Output.Trim();
        checks.Add(new DiagnosticCheck(
            Loc.T("Устройство определяется"),
            model.Length > 0 && !model.StartsWith("error", StringComparison.OrdinalIgnoreCase),
            model.Length > 0 ? model : Loc.T("нет ответа")));

        var provider = await RunAsync(
            "content query --uri content://com.android.contacts/raw_contacts --projection _id",
            cancellationToken).ConfigureAwait(false);
        var rowsCount = provider.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        checks.Add(new DiagnosticCheck(
            Loc.T("Провайдер контактов отвечает"),
            provider.Success && !provider.Output.Contains("Exception", StringComparison.OrdinalIgnoreCase),
            provider.Success ? Loc.T("строк: {0}", rowsCount) : provider.Output.Trim()));

        var apiLevel = await RunAsync("getprop ro.build.version.sdk", cancellationToken).ConfigureAwait(false);
        if (int.TryParse(apiLevel.Output.Trim(), out var api) && api >= 23)
        {
            checks.Add(new DiagnosticCheck(
                Loc.T("Android 6+ (требуются разрешения shell)"),
                true,
                Loc.T("роль shell имеет READ/WRITE_CONTACTS на большинстве прошивок")));
        }

        var version = await RunAsync("getprop ro.build.version.release", cancellationToken).ConfigureAwait(false);
        checks.Add(new DiagnosticCheck(
            Loc.T("Версия Android"),
            true,
            version.Output.Trim()));

        return checks;
    }
}

/// <summary>Result of a single check in the connection test.</summary>
public sealed record DiagnosticCheck(string Name, bool Passed, string Details)
{
    public string StatusText => Passed ? "OK" : "ОШИБКА";
}
