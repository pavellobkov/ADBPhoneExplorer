using ADBPhoneExplorer.Core.Settings;

namespace ADBPhoneExplorer.App.Services;

/// <summary>
/// Application diagnostics log: short stage marks (what was clicked, what is being applied,
/// how long it took). It is needed so that after the machine hangs it is clear what the
/// application was doing in the last seconds — the regular <see cref="ErrorLog"/> logs only errors,
/// and a hang leaves no error behind.
/// </summary>
/// <remarks>
/// The file is opened for append on every mark and immediately flushed to disk
/// (no in-memory cache): even a hard reboot will not lose the last lines.
/// </remarks>
public static class DiagnosticsLog
{
    private const int MaxFileSize = 5 * 1024 * 1024;

    private static readonly object Sync = new();

    /// <summary>Path to the diagnostics log (next to settings.json).</summary>
    public static string FilePath => Path.Combine(SettingsStore.DefaultDirectory, "diag.log");

    /// <summary>The last stage mark (for the UI thread watchdog).</summary>
    public static string CurrentStage { get; private set; } = "запуск";

    /// <summary>Writes a stage line to the log.</summary>
    public static void Mark(string stage, string? details = null)
    {
        lock (Sync)
        {
            CurrentStage = stage;

            var line = $"{DateTime.Now:HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {stage}" +
                       (details is null ? string.Empty : " — " + details);

            try
            {
                var directory = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxFileSize)
                {
                    File.Delete(FilePath);
                }

                // File.AppendAllText opens the file with FileShare.Read, appends and closes —
                // once it returns, the line is already on disk.
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
            catch (Exception)
            {
                // Diagnostics must not get in the way of the application.
            }
        }
    }

    /// <summary>Convenient wrapper: runs an action, writes the stage before and after with its duration.</summary>
    public static void Timing(string stage, Action action)
    {
        var started = Environment.TickCount64;
        Mark(stage + ": начало");
        try
        {
            action();
        }
        finally
        {
            Mark(stage + ": конец", $"{Environment.TickCount64 - started} мс");
        }
    }
}
