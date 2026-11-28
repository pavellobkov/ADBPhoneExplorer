using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Adb;
using ADBPhoneExplorer.Core.Settings;
using Xunit;

namespace ADBPhoneExplorer.Core.Tests;

/// <summary>
/// Tests of working with a real ADB server. No device is required:
/// they check adb discovery, version detection and a proper error when no phone is present.
/// If adb is not installed on the system, the tests are marked as skipped (in effect they simply do not check anything).
/// </summary>
/// <summary>Helper: temporarily switches the UI language inside a test.</summary>
internal static class GlobalLanguageSettings
{
    public static (ADBPhoneExplorer.Core.Localization.Language Previous, Action Restore) Russian()
    {
        var localizer = ADBPhoneExplorer.Core.Localization.Localizer.Instance;
        var previous = localizer.Language;
        localizer.SetLanguage(ADBPhoneExplorer.Core.Localization.Language.Russian);
        return (previous, () => localizer.SetLanguage(previous));
    }
}

public class AdbTransportTests
{
    private static bool AdbAvailable => File.Exists(AdbShellTransport.ResolveAdbPath(null)) ||
                                        !string.IsNullOrEmpty(AdbShellTransport.ResolveAdbPath(null));

    [Fact]
    public void Finds_Adb_Executable()
    {
        var path = AdbShellTransport.ResolveAdbPath(null);
        Assert.False(string.IsNullOrWhiteSpace(path));
        Assert.True(File.Exists(path) || path.Equals("adb", StringComparison.OrdinalIgnoreCase) ||
                    path.Equals("adb.exe", StringComparison.OrdinalIgnoreCase),
            $"adb не найден, получено: {path}");
    }

    [Fact]
    public void Uses_Configured_Adb_Path_When_Given()
    {
        var resolved = AdbShellTransport.ResolveAdbPath("/usr/bin/adb");
        Assert.Equal("/usr/bin/adb", resolved);
    }

    [Fact]
    public async Task Reads_Adb_Version_From_Command_Line()
    {
        if (!AdbAvailable)
        {
            return;
        }

        var path = AdbShellTransport.ResolveAdbPath(null);
        var version = await AdbShellTransport.ProbeAdbVersionAsync(path);

        Assert.NotNull(version);
        Assert.Contains("Android Debug Bridge", version);
    }

    [Fact]
    public async Task Connect_Without_Device_Throws_Readable_Error()
    {
        if (!AdbAvailable)
        {
            return;
        }

        var transport = new AdbShellTransport(new ConnectionSettings
        {
            Mode = ConnectionMode.Usb,
            CommandTimeoutSeconds = 15
        });

        var devices = await AdbShellTransport.ListDevicesAsync();
        if (devices.Count > 0)
        {
            // There is a connected device on the system — so check that the connection succeeds.
            var connected = await transport.ConnectAsync();
            Assert.True(connected);
            Assert.NotEqual("Android", transport.DisplayName);
            await transport.DisposeAsync();
            return;
        }

        var previous = GlobalLanguageSettings.Russian();
        try
        {
            var exception = await Assert.ThrowsAsync<DeviceConnectionException>(() =>
                transport.ConnectAsync(new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token));

            Assert.Contains("Устройство не найдено", exception.Message);
        }
        finally
        {
            previous.Restore();
        }
        Assert.False(transport.IsConnected);
    }

    [Fact]
    public async Task Execute_When_Not_Connected_Tries_Reconnect_And_Fails_Cleanly()
    {
        if (!AdbAvailable)
        {
            return;
        }

        if ((await AdbShellTransport.ListDevicesAsync()).Count > 0)
        {
            return; // there is a phone on this machine — the «no connection» scenario cannot be reproduced
        }

        var transport = new AdbShellTransport(new ConnectionSettings { Mode = ConnectionMode.Usb });

        await Assert.ThrowsAsync<DeviceConnectionException>(() =>
            transport.ExecuteAsync("echo hi", new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token));
    }
}
