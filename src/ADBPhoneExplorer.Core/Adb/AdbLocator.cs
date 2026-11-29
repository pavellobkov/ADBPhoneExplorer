using System.Diagnostics;

namespace ADBPhoneExplorer.Core.Adb;

/// <summary>
/// Search for the <c>adb</c> executable on the current machine.
/// </summary>
/// <remarks>
/// The order is: the path from the settings → the <c>PATH</c> variable → the Android SDK
/// environment variables → the folder of the application → the usual installation folders of
/// the platform (the Android Studio SDK location on Windows lives in
/// <c>%LOCALAPPDATA%\Android\Sdk\platform-tools</c>, which is why a plain <c>PATH</c> lookup was
/// not enough). The same search runs on Linux and macOS.
/// </remarks>
public static class AdbLocator
{
    /// <summary>File name of the executable on the current platform.</summary>
    public static string ExecutableName => OperatingSystem.IsWindows() ? "adb.exe" : "adb";

    /// <summary>
    /// Finds the executable. Returns <c>null</c> when adb is not installed anywhere known.
    /// </summary>
    public static string? Resolve(string? configured)
    {
        foreach (var candidate in Candidates(configured))
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
            catch (Exception)
            {
                // An invalid path in the settings must not break the search.
            }
        }

        return null;
    }

    /// <summary>
    /// The places that are checked, in order. The list is also shown to the user in the error
    /// message, so it has to stay short enough to read.
    /// </summary>
    public static IReadOnlyList<string> Candidates(string? configured)
    {
        var candidates = new List<string>();
        var executable = ExecutableName;

        // 1. The path from the settings (a folder or a full path to the executable).
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var trimmed = configured.Trim().Trim('"');
            candidates.Add(trimmed);

            if (Directory.Exists(trimmed))
            {
                candidates.Add(Path.Combine(trimmed, executable));
            }
            else if (!trimmed.EndsWith(executable, StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(trimmed + executable);
            }
        }

        // 2. PATH.
        var pathVariable = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            candidates.Add(Path.Combine(directory.Trim().Trim('"'), executable));
        }

        // 3. Android SDK environment variables.
        foreach (var variable in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT", "ANDROID_SDK", "ANDROID_USER_HOME" })
        {
            var root = Environment.GetEnvironmentVariable(variable);
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var trimmed = root.Trim().Trim('"');
            candidates.Add(Path.Combine(trimmed, "platform-tools", executable));
            candidates.Add(Path.Combine(trimmed, executable));
        }

        // 4. Next to the application: a bundled "platform-tools" folder is picked up as well.
        var applicationDirectory = AppContext.BaseDirectory;
        candidates.Add(Path.Combine(applicationDirectory, executable));
        candidates.Add(Path.Combine(applicationDirectory, "platform-tools", executable));

        // 5. The usual places of the platform.
        candidates.AddRange(WellKnownLocations(executable));

        return candidates;
    }

    /// <summary>Checks that the executable really runs and prints its version.</summary>
    public static async Task<string?> ProbeVersionAsync(string adbPath, CancellationToken cancellationToken = default)
    {
        try
        {
            var startInfo = new ProcessStartInfo(adbPath, "version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            var text = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static IEnumerable<string> WellKnownLocations(string executable)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var systemDrive = Path.GetPathRoot(home) ?? "C:\\";

            // Android Studio installs the platform-tools here by default.
            yield return Path.Combine(localAppData, "Android", "Sdk", "platform-tools", executable);
            yield return Path.Combine(localAppData, "Android", "platform-tools", executable);
            yield return Path.Combine(roaming, "Android", "Sdk", "platform-tools", executable);
            yield return Path.Combine(home, "AppData", "Local", "Android", "Sdk", "platform-tools", executable);
            yield return Path.Combine(home, "platform-tools", executable);
            yield return Path.Combine(systemDrive, "platform-tools", executable);
            yield return Path.Combine(programFiles, "Android", "platform-tools", executable);
            yield return Path.Combine(programFilesX86, "Android", "platform-tools", executable);
            yield return Path.Combine(programFiles, "platform-tools", executable);
            yield return Path.Combine(home, "scoop", "apps", "adb", "current", "adb.exe");
            yield return Path.Combine(localAppData, "Microsoft", "WinGet", "Packages", "Google.PlatformTools", executable);
            yield break;
        }

        if (OperatingSystem.IsMacOS())
        {
            yield return "/opt/homebrew/bin/adb";
            yield return "/usr/local/bin/adb";
            yield return Path.Combine(home, "Library", "Android", "sdk", "platform-tools", executable);
            yield return "/Applications/Android Studio.app/Contents/sdk/platform-tools/adb";
            yield break;
        }

        yield return "/usr/bin/adb";
        yield return "/usr/local/bin/adb";
        yield return "/snap/bin/adb";
        yield return "/usr/lib/android-sdk/platform-tools/adb";
        yield return "/opt/android-sdk/platform-tools/adb";
        yield return "/opt/android-sdk-linux/platform-tools/adb";
        yield return Path.Combine(home, "Android", "Sdk", "platform-tools", executable);
        yield return Path.Combine(home, "Android", "platform-tools", executable);
    }
}
