using System.IO.Compression;
using System.Net.Http;

namespace ADBPhoneExplorer.Core.Adb;

/// <summary>
/// Download of Android SDK Platform-Tools (the package that contains <c>adb</c>).
/// </summary>
/// <remarks>
/// The platform-tools binaries are not shipped with the application: Google distributes them
/// under the Android SDK terms, which do not allow putting the prebuilt archive into another
/// product. Downloading them from the official address on demand is exactly what Android Studio
/// does, so the application asks the user first and then fetches
/// <c>platform-tools-latest-&lt;platform&gt;.zip</c> into its own folder.
/// </remarks>
public static class PlatformToolsInstaller
{
    /// <summary>Official archives (the same URLs the SDK manager uses).</summary>
    public const string WindowsUrl = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";
    public const string MacUrl = "https://dl.google.com/android/repository/platform-tools-latest-darwin.zip";
    public const string LinuxUrl = "https://dl.google.com/android/repository/platform-tools-latest-linux.zip";

    /// <summary>Approximate download size, shown to the user before downloading.</summary>
    public const double ApproximateMegabytes = 15;

    /// <summary>Download address for the current platform.</summary>
    public static string DownloadUrl =>
        OperatingSystem.IsWindows() ? WindowsUrl
        : OperatingSystem.IsMacOS() ? MacUrl
        : LinuxUrl;

    /// <summary>Where the archive is unpacked: the per-user application data folder.</summary>
    public static string InstallDirectory
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(root))
            {
                root = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
            }

            return Path.Combine(root, "ADBPhoneExplorer", "platform-tools");
        }
    }

    /// <summary>
    /// Makes sure adb is available: returns the already installed one, or downloads and unpacks
    /// platform-tools. Returns <c>null</c> when the download failed.
    /// </summary>
    public static async Task<string?> EnsureAsync(
        HttpClient? client = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var existing = AdbLocator.Resolve(null);
        if (existing is not null)
        {
            return existing;
        }

        var target = Path.Combine(InstallDirectory, AdbLocator.ExecutableName);
        if (File.Exists(target))
        {
            return target;
        }

        var http = client ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        var archive = Path.Combine(Path.GetTempPath(), "adbpe-platform-tools-" + Guid.NewGuid().ToString("N") + ".zip");

        try
        {
            Directory.CreateDirectory(InstallDirectory);
            await DownloadAsync(http, DownloadUrl, archive, progress, cancellationToken).ConfigureAwait(false);
            return Extract(archive, InstallDirectory);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            try
            {
                if (File.Exists(archive))
                {
                    File.Delete(archive);
                }
            }
            catch (Exception)
            {
                // The temporary file is not important.
            }
        }
    }

    /// <summary>Downloads the archive to <paramref name="targetPath"/> reporting the progress.</summary>
    public static async Task DownloadAsync(
        HttpClient client,
        string url,
        string targetPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await client
            .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? 0;
        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var target = File.Create(targetPath);

        var buffer = new byte[81920];
        long copied = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            copied += read;

            if (total > 0)
            {
                progress?.Report(Math.Min(100.0, copied * 100.0 / total));
            }
        }
    }

    /// <summary>
    /// Unpacks the archive into <paramref name="targetDirectory"/> and returns the path of the
    /// executable inside it. The archive contains a single <c>platform-tools</c> folder.
    /// </summary>
    public static string? Extract(string archivePath, string targetDirectory)
    {
        var work = Path.Combine(Path.GetTempPath(), "adbpe-platform-tools-" + Guid.NewGuid().ToString("N"));
        try
        {
            ZipFile.ExtractToDirectory(archivePath, work, overwriteFiles: true);

            // The archives of other platforms are accepted as well (useful for tests and for
            // unpacking a Windows archive on Linux): the first match wins.
            var executable = new[] { AdbLocator.ExecutableName, "adb", "adb.exe" }
                .Select(name => Directory
                    .EnumerateFiles(work, name, SearchOption.AllDirectories)
                    .FirstOrDefault())
                .FirstOrDefault(found => found is not null);

            if (executable is null)
            {
                return null;
            }

            var source = Path.GetDirectoryName(executable)!;
            Directory.CreateDirectory(targetDirectory);

            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(source, file);
                var destination = Path.Combine(targetDirectory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination, overwrite: true);
            }

            var result = Path.Combine(targetDirectory, Path.GetFileName(executable));
            if (!OperatingSystem.IsWindows())
            {
                // The executable bit is lost in the zip.
                File.SetUnixFileMode(result,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }

            return File.Exists(result) ? result : null;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            try
            {
                if (Directory.Exists(work))
                {
                    Directory.Delete(work, recursive: true);
                }
            }
            catch (Exception)
            {
                // Temporary files are cleaned up by the system anyway.
            }
        }
    }
}
