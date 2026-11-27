using ADBPhoneExplorer.Core.Settings;

namespace ADBPhoneExplorer.App.Services;

/// <summary>
/// Диагностический журнал приложения: короткие метки этапов (что нажали, что применяется,
/// сколько заняло). Нужен, чтобы после зависания машины было видно, чем занималось
/// приложение в последние секунды, — обычный <see cref="ErrorLog"/> пишет только ошибки,
/// а зависание ошибки не оставляет.
/// </summary>
/// <remarks>
/// Файл открывается на дозапись при каждой метке и сразу сбрасывается на диск
/// (никакого кэша в памяти): даже жёсткий ребут не потеряет последние строки.
/// </remarks>
public static class DiagnosticsLog
{
    private const int MaxFileSize = 5 * 1024 * 1024;

    private static readonly object Sync = new();

    /// <summary>Путь к диагностическому журналу (рядом с settings.json).</summary>
    public static string FilePath => Path.Combine(SettingsStore.DefaultDirectory, "diag.log");

    /// <summary>Последний отмеченный этап (для сторожа UI-потока).</summary>
    public static string CurrentStage { get; private set; } = "запуск";

    /// <summary>Пишет строку этапа в журнал.</summary>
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

                // File.AppendAllText открывает файл с FileShare.Read, дописывает и закрывает —
                // после возврата строка уже на диске.
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
            catch (Exception)
            {
                // Диагностика не должна мешать приложению.
            }
        }
    }

    /// <summary>Удобная обёртка: выполняет действие, пишет этап до и после с длительностью.</summary>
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
