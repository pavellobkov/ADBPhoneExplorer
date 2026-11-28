using System.Text;
using ADBPhoneExplorer.Core.Settings;

namespace ADBPhoneExplorer.App.Services;

/// <summary>
/// Application error log: collects error texts into a file so that they can be
/// copied or forwarded as words instead of a screenshot.
/// </summary>
public static class ErrorLog
{
    private const int MaxFileSize = 512 * 1024;

    private static readonly object Sync = new();

    /// <summary>Path to the error log file.</summary>
    public static string FilePath => Path.Combine(SettingsStore.DefaultDirectory, "errors.log");

    /// <summary>The last error (for the "Copy last error" menu item).</summary>
    public static string? LastError { get; private set; }

    /// <summary>Writes the error to the log and remembers its text.</summary>
    public static void Record(string title, string message)
    {
        var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} — {title}{Environment.NewLine}{message}";

        lock (Sync)
        {
            LastError = text;

            try
            {
                var directory = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                // Do not let the log grow indefinitely.
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxFileSize)
                {
                    File.Delete(FilePath);
                }

                File.AppendAllText(FilePath, text + Environment.NewLine + new string('-', 60) + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch (Exception)
            {
                // The error log must not fail itself.
            }
        }
    }

    /// <summary>Reads the last log entries.</summary>
    public static string ReadAll()
    {
        try
        {
            return File.Exists(FilePath) ? File.ReadAllText(FilePath) : string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    /// <summary>Convenient wrapper for tests and the screenshot tool.</summary>
    public static void RecordForTests(string title, string message) => Record(title, message);

    /// <summary>Full error text for copying to the clipboard.</summary>
    public static string BuildCopyText(string title, string message) =>
        $"{title}{Environment.NewLine}{Environment.NewLine}{message}";
}
