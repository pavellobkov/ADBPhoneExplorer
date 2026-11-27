using System.Text;
using ADBPhoneExplorer.Core.Settings;

namespace ADBPhoneExplorer.App.Services;

/// <summary>
/// Журнал ошибок приложения: складывает текст ошибок в файл, чтобы его можно было
/// скопировать или переслать словами, а не скриншотом.
/// </summary>
public static class ErrorLog
{
    private const int MaxFileSize = 512 * 1024;

    private static readonly object Sync = new();

    /// <summary>Путь к файлу журнала ошибок.</summary>
    public static string FilePath => Path.Combine(SettingsStore.DefaultDirectory, "errors.log");

    /// <summary>Последняя ошибка (для пункта меню «Копировать последнюю ошибку»).</summary>
    public static string? LastError { get; private set; }

    /// <summary>Записывает ошибку в журнал и запоминает её текст.</summary>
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

                // Не даём журналу расти бесконечно.
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxFileSize)
                {
                    File.Delete(FilePath);
                }

                File.AppendAllText(FilePath, text + Environment.NewLine + new string('-', 60) + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch (Exception)
            {
                // Журнал ошибок не должен сам падать.
            }
        }
    }

    /// <summary>Читает последние записи журнала.</summary>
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

    /// <summary>Удобная обёртка для тестов и инструмента скриншотов.</summary>
    public static void RecordForTests(string title, string message) => Record(title, message);

    /// <summary>Полный текст ошибки для копирования в буфер обмена.</summary>
    public static string BuildCopyText(string title, string message) =>
        $"{title}{Environment.NewLine}{Environment.NewLine}{message}";
}
