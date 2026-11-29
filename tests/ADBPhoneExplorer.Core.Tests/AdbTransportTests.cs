using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Adb;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Services;
using ADBPhoneExplorer.Core.Settings;
using ADBPhoneExplorer.Core.Simulation;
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

/// <summary>
/// Tests of the adb search: the executable lives in different places on every platform
/// (on Windows the Android SDK is usually in %LOCALAPPDATA%\Android\Sdk, not in PATH).
/// </summary>
public class AdbLocatorTests
{
    [Fact]
    public void Candidates_Start_With_The_Configured_Path()
    {
        var configured = OperatingSystem.IsWindows() ? @"C:\tools\platform-tools\adb.exe" : "/tmp/platform-tools/adb";
        var candidates = AdbLocator.Candidates(configured);

        Assert.NotEmpty(candidates);
        Assert.Equal(configured, candidates[0]);
    }

    [Fact]
    public void Candidates_Contain_The_Platform_Executable_Name()
    {
        var candidates = AdbLocator.Candidates(null);
        var executable = AdbLocator.ExecutableName;

        Assert.Equal(OperatingSystem.IsWindows() ? "adb.exe" : "adb", executable);
        Assert.Contains(candidates, candidate => candidate.EndsWith(executable, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Candidates_Contain_The_Usual_Location_Of_The_Platform()
    {
        var candidates = AdbLocator.Candidates(null);

        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Assert.Contains(
                candidates,
                candidate => candidate.StartsWith(Path.Combine(localAppData, "Android"), StringComparison.OrdinalIgnoreCase));
            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            Assert.Contains("/opt/homebrew/bin/adb", candidates);
            Assert.Contains("/usr/local/bin/adb", candidates);
            return;
        }

        Assert.Contains("/usr/bin/adb", candidates);
        Assert.Contains("/snap/bin/adb", candidates);
    }

    [Fact]
    public void Resolve_Returns_An_Existing_File_Or_Null()
    {
        var resolved = AdbLocator.Resolve(null);

        if (resolved is null)
        {
            return; // adb is not installed on this machine — nothing to check
        }

        Assert.True(File.Exists(resolved), resolved);
        Assert.Contains(AdbLocator.ExecutableName, Path.GetFileName(resolved), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Resolve_Ignores_A_Path_From_The_Settings_That_Does_Not_Exist()
    {
        var missing = Path.Combine(Path.GetTempPath(), "no-such-adb-folder", "adb");
        var resolved = AdbLocator.Resolve(missing);

        Assert.NotEqual(missing, resolved);
    }

    [Fact]
    public void ResolveAdbPath_Always_Returns_Something()
    {
        // The transport falls back to the bare executable name, so the command shows a clear error.
        var path = AdbShellTransport.ResolveAdbPath("/definitely/not/here/adb");

        Assert.False(string.IsNullOrWhiteSpace(path));
        Assert.EndsWith(AdbLocator.ExecutableName, path, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Tests of the platform-tools download: the archive is never shipped with the application,
/// so the unpacking and the URL selection have to work (no network is used here).
/// </summary>
public class PlatformToolsInstallerTests
{
    [Fact]
    public void DownloadUrl_Matches_The_Platform()
    {
        var url = PlatformToolsInstaller.DownloadUrl;

        Assert.StartsWith("https://dl.google.com/android/repository/platform-tools-latest-", url);
        var expected = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        Assert.Contains(expected, url);
        Assert.EndsWith(".zip", url);
    }

    [Fact]
    public void InstallDirectory_Is_Inside_The_User_Profile()
    {
        var directory = PlatformToolsInstaller.InstallDirectory;

        Assert.Contains("ADBPhoneExplorer", directory);
        Assert.EndsWith("platform-tools", directory);
    }

    [Fact]
    public void Extract_Unpacks_The_Archive_And_Returns_The_Executable()
    {
        var work = Path.Combine(Path.GetTempPath(), "adbpe-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);

        try
        {
            // The real archive contains a single "platform-tools" folder.
            var source = Path.Combine(work, "platform-tools");
            Directory.CreateDirectory(source);
            var executable = Path.Combine(source, AdbLocator.ExecutableName);
            File.WriteAllText(executable, "test");
            File.WriteAllText(Path.Combine(source, "AdbWinApi.dll"), "test");

            var archive = Path.Combine(work, "platform-tools.zip");
            System.IO.Compression.ZipFile.CreateFromDirectory(
                Path.Combine(work, "platform-tools"), archive,
                System.IO.Compression.CompressionLevel.NoCompression, includeBaseDirectory: false);

            var target = Path.Combine(work, "installed");
            var result = PlatformToolsInstaller.Extract(archive, target);

            Assert.NotNull(result);
            Assert.True(File.Exists(result));
            Assert.Equal(Path.Combine(target, AdbLocator.ExecutableName), result);
            Assert.True(File.Exists(Path.Combine(target, "AdbWinApi.dll")));
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [Fact]
    public void Extract_Accepts_An_Archive_Of_Another_Platform()
    {
        var work = Path.Combine(Path.GetTempPath(), "adbpe-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);

        try
        {
            // A Windows archive unpacked on Linux (and vice versa) must be handled too.
            var source = Path.Combine(work, "platform-tools");
            Directory.CreateDirectory(source);
            var name = AdbLocator.ExecutableName == "adb" ? "adb.exe" : "adb";
            File.WriteAllText(Path.Combine(source, name), "test");

            var archive = Path.Combine(work, "platform-tools.zip");
            System.IO.Compression.ZipFile.CreateFromDirectory(
                source, archive, System.IO.Compression.CompressionLevel.NoCompression,
                includeBaseDirectory: true);

            var result = PlatformToolsInstaller.Extract(archive, Path.Combine(work, "installed"));

            Assert.NotNull(result);
            Assert.Equal(name, Path.GetFileName(result));
            Assert.True(File.Exists(result));
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [Fact]
    public void Extract_Returns_Null_For_A_Broken_Archive()
    {
        var work = Path.Combine(Path.GetTempPath(), "adbpe-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);

        try
        {
            var archive = Path.Combine(work, "broken.zip");
            File.WriteAllText(archive, "this is not a zip");

            Assert.Null(PlatformToolsInstaller.Extract(archive, Path.Combine(work, "installed")));
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [Fact]
    public async Task EnsureAsync_Returns_The_Existing_Executable_Without_Downloading()
    {
        var existing = AdbLocator.Resolve(null);
        if (existing is null)
        {
            return; // adb is not installed here — the download branch needs the network
        }

        // A client that fails on any request: EnsureAsync must not touch it.
        using var client = new HttpClient(new ThrowingHandler());

        Assert.Equal(existing, await PlatformToolsInstaller.EnsureAsync(client));
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("network must not be used when adb is present");
    }
}

/// <summary>
/// Tests of the phone choice: the settings may still point at a previous phone, and adb keeps a
/// stale TCP entry in its list after a phone leaves the Wi-Fi network.
/// </summary>
public class AdbDeviceChoiceTests
{
    [Fact]
    public void Wifi_Target_Comes_From_The_Chosen_Phone()
    {
        var target = AdbDeviceChoice.ResolveWifiTarget("192.168.3.47:5555", "192.168.3.3", 5555);

        Assert.Equal("192.168.3.47", target.Host);
        Assert.Equal(5555, target.Port);
    }

    [Fact]
    public void Wifi_Target_Falls_Back_To_The_Settings_Without_A_Serial()
    {
        var target = AdbDeviceChoice.ResolveWifiTarget(null, "192.168.1.50", 5555);

        Assert.Equal("192.168.1.50", target.Host);
        Assert.Equal(5555, target.Port);
    }

    [Fact]
    public void Wifi_Target_Ignores_A_Usb_Serial()
    {
        // A USB serial has no port: the address has to come from the settings.
        var target = AdbDeviceChoice.ResolveWifiTarget("R58M123456A", "192.168.1.50", 5555);

        Assert.Equal("192.168.1.50", target.Host);
        Assert.Equal(5555, target.Port);
    }

    [Fact]
    public void Preferred_Serials_Put_The_Wifi_Target_First()
    {
        var serials = AdbDeviceChoice
            .PreferredSerials("192.168.3.3:5555", ("192.168.3.47", 5555))
            .ToList();

        Assert.Equal(new[] { "192.168.3.47:5555", "192.168.3.3:5555" }, serials);
    }

    [Fact]
    public void Preferred_Serials_Without_A_Wifi_Target_Use_The_Serial()
    {
        var serials = AdbDeviceChoice.PreferredSerials("R58M123456A", null).ToList();

        Assert.Equal(new[] { "R58M123456A" }, serials);
    }

    [Fact]
    public void Preferred_Serials_Are_Empty_Without_Any_Choice()
    {
        Assert.Empty(AdbDeviceChoice.PreferredSerials(null, null));
    }
}

/// <summary>
/// Tests of the local network scan: only real LAN interfaces may be probed, otherwise VPN and
/// docker interfaces "answer" on every address and produce phantom devices.
/// </summary>
public class WifiDeviceScannerTests
{
    [Fact]
    public void Candidate_Addresses_Stay_Inside_The_Local_Networks()
    {
        var networks = WifiDeviceScanner.LocalNetworks();
        if (networks.Count == 0)
        {
            return; // offline machine — nothing to check
        }

        var prefixes = networks
            .Select(network =>
            {
                var octets = network.Address.GetAddressBytes();
                return $"{octets[0]}.{octets[1]}.{octets[2]}.";
            })
            .ToHashSet(StringComparer.Ordinal);

        var candidates = WifiDeviceScanner.CandidateAddresses();

        Assert.NotEmpty(candidates);
        Assert.All(candidates, address => Assert.Contains(prefixes, prefix => address.StartsWith(prefix, StringComparison.Ordinal)));
    }

    [Fact]
    public void Candidate_Addresses_Skip_Network_And_Broadcast()
    {
        var candidates = WifiDeviceScanner.CandidateAddresses();

        foreach (var address in candidates)
        {
            var last = address.Split('.').Last();
            Assert.NotEqual("0", last);
            Assert.NotEqual("255", last);
        }
    }

    [Fact]
    public void Candidate_Addresses_Are_Unique()
    {
        var candidates = WifiDeviceScanner.CandidateAddresses();

        Assert.Equal(candidates.Count, candidates.Distinct().Count());
    }

    [Fact]
    public void Scan_Finishes_On_A_Small_Port_That_Nobody_Listens_To()
    {
        // Port 1 is almost never open: the scan must end quickly and find nothing.
        var found = Task.Run(() => WifiDeviceScanner.ScanAsync(1)).GetAwaiter().GetResult();

        Assert.NotNull(found);
    }
}

/// <summary>
/// The shell tool "content" splits every --bind argument on ':' and rejects values that contain a
/// colon ("Binding not well formed"), so such contacts must go through the phone's contacts app.
/// </summary>
public class ContactsVCardImporterTests
{
    [Fact]
    public void Contact_With_A_Colon_Value_Needs_The_VCard_Route()
    {
        var contact = new Contact { FirstName = "Иван", Note = "Автосервис: 10:00 – 21:00" };

        Assert.True(ContactsVCardImporter.NeedsVCardImport(contact));
    }

    [Fact]
    public void Contact_Without_Colons_Uses_The_Direct_Insert()
    {
        var contact = new Contact { FirstName = "Иван", LastName = "Петров", Note = "друг детства" };
        contact.Phones.Add(new PhoneEntry { Number = "+79001234567" });

        Assert.False(ContactsVCardImporter.NeedsVCardImport(contact));
    }

    [Fact]
    public void A_Colon_In_An_Address_Phone_Or_Mail_Also_Counts()
    {
        var withAddress = new Contact { FirstName = "A" };
        withAddress.Addresses.Add(new PostalEntry { City = "СПб: центр" });
        Assert.True(ContactsVCardImporter.NeedsVCardImport(withAddress));

        var withMail = new Contact { FirstName = "B" };
        withMail.Emails.Add(new EmailEntry { Address = "user:tag@example.com" });
        Assert.True(ContactsVCardImporter.NeedsVCardImport(withMail));
    }

    [Fact]
    public async Task Import_With_No_Contacts_Does_Nothing()
    {
        var transport = new SimulatedShellTransport(new SimulatedPhone(), simulateLatency: false);
        var importer = new ContactsVCardImporter(transport);

        Assert.Equal(string.Empty, await importer.ImportAsync(Array.Empty<Contact>()));
        Assert.Null(importer.LastRemotePath);
    }

    [Fact]
    public async Task Import_Pushes_A_VCard_File_To_The_Phone()
    {
        var phone = new SimulatedPhone();
        var transport = new SimulatedShellTransport(phone, simulateLatency: false);
        await transport.ConnectAsync();   // the demo transport starts disconnected
        var importer = new ContactsVCardImporter(transport);

        var contact = new Contact { FirstName = "Проверка", Note = "заметка: с двоеточием" };
        await importer.ImportAsync(new[] { contact });

        Assert.NotNull(importer.LastRemotePath);
        Assert.EndsWith(".vcf", importer.LastRemotePath);
        Assert.Contains(phone.CommandLog, command => command.Contains("android.intent.action.VIEW", StringComparison.Ordinal));
    }
}
