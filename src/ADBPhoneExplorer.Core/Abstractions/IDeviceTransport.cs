using System.Collections.Immutable;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Abstractions;

/// <summary>Как приложение общается с телефоном.</summary>
public enum ConnectionKind
{
    /// <summary>USB-подключение через ADB-сервер (порт 5037).</summary>
    Usb,

    /// <summary>ADB over Wi-Fi (<c>adb tcpip</c> / <c>adb connect host:port</c>).</summary>
    TcpIp,

    /// <summary>Встроенный симулятор телефона — работает без реального устройства.</summary>
    Demo
}

/// <summary>
/// Транспорт, умеющий выполнять shell-команды на Android-устройстве.
/// Реализации: <c>AdbShellTransport</c> (AdvancedSharpAdbClient) и <c>SimulatedShellTransport</c> (демо-режим).
/// </summary>
public interface IDeviceTransport : IAsyncDisposable
{
    /// <summary>Человекочитаемое имя устройства, например "Samsung Galaxy S12".</summary>
    string DisplayName { get; }

    /// <summary>Тип соединения (USB / Wi-Fi / демо).</summary>
    ConnectionKind Kind { get; }

    /// <summary>Подключено ли устройство прямо сейчас.</summary>
    bool IsConnected { get; }

    /// <summary>Вызывается, когда связь с устройством потеряна.</summary>
    event EventHandler<string>? ConnectionLost;

    /// <summary>Устанавливает соединение. Возвращает <c>true</c> при успехе.</summary>
    Task<bool> ConnectAsync(CancellationToken cancellationToken = default);

    /// <summary>Разрывает соединение.</summary>
    Task DisconnectAsync(CancellationToken cancellationToken = default);

    /// <summary>Выполняет shell-команду на устройстве и возвращает результат.</summary>
    Task<ShellResult> ExecuteAsync(string command, CancellationToken cancellationToken = default);

    /// <summary>Копирует локальный файл на устройство (adb push).</summary>
    Task PushFileAsync(string localPath, string remotePath, CancellationToken cancellationToken = default);

    /// <summary>Копирует файл с устройства на компьютер (adb pull).</summary>
    Task PullFileAsync(string remotePath, string localPath, CancellationToken cancellationToken = default);

    /// <summary>Список элементов каталога на устройстве (для обозревателя файлов).</summary>
    Task<IReadOnlyList<RemoteFileEntry>> ListDirectoryAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Удаляет файл или каталог на устройстве.</summary>
    Task DeletePathAsync(string path, bool recursive, CancellationToken cancellationToken = default);

    /// <summary>Создаёт каталог на устройстве.</summary>
    Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default);
}

/// <summary>Элемент файловой системы телефона.</summary>
public sealed class RemoteFileEntry
{
    public required string Path { get; init; }

    public required string Name { get; init; }

    public bool IsDirectory { get; init; }

    public long Size { get; init; }

    public DateTimeOffset? Modified { get; init; }

    public string SizeText => IsDirectory ? string.Empty : FormatSize(Size);

    public string DateText => Modified?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? string.Empty;

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => bytes + " B",
        < 1024 * 1024 => (bytes / 1024.0).ToString("0.0") + " KB",
        < 1024L * 1024 * 1024 => (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB",
        _ => (bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.0") + " GB"
    };
}

/// <summary>Результат выполнения shell-команды на устройстве.</summary>
public sealed class ShellResult
{
    private static readonly string[] ErrorMarkers =
    {
        "Exception",
        "Error while accessing provider",
        "Error: ",
        "error: ",
        "Permission Denial",
        "SecurityException",
        "java.lang.",
        "android.os.",
        "You do not have permission",
        "requires the",
        "No content provider",
        "Unable to find provider",
        "not found",
        "command not found",
        "invalid uri",
        "Invalid argument",
        "Unknown column",
        "no such table",
        "SQLiteException"
    };

    public ShellResult(string command, string output, int? exitCode = null, string? error = null)
    {
        Command = command;
        Output = output ?? string.Empty;
        ExitCode = exitCode;
        Error = error ?? string.Empty;
    }

    /// <summary>Команда, которая выполнялась (полезно для журнала).</summary>
    public string Command { get; }

    /// <summary>stdout команды (для adb shell stderr объединён с stdout).</summary>
    public string Output { get; }

    /// <summary>stderr, если транспорт его разделяет.</summary>
    public string Error { get; }

    /// <summary>Код возврата, если он известен транспорту.</summary>
    public int? ExitCode { get; }

    /// <summary>Исполнилась ли команда успешно. При неизвестном коде возврата используется эвристика по тексту.</summary>
    public bool Success
    {
        get
        {
            if (ExitCode is > 0)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(Error))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(Output))
            {
                // Пустой вывод при неизвестном коде возврата: для content-команд это нормально
                // только для update/delete, где печатается "Updated: 0"/"Deleted: 0" — то есть не пусто.
                return ExitCode is 0;
            }

            // ВАЖНО: утилита content на части прошивок (Samsung) печатает "[ERROR] …"
            // и «usage: …», но возвращает код 0. Поэтому текст проверяем всегда.
            if (LooksLikeFatalToolError(Output))
            {
                return false;
            }

            if (ExitCode is 0)
            {
                return true;
            }

            return !LooksLikeError(Output);
        }
    }

    /// <summary>
    /// Явные признаки того, что утилита на телефоне отказалась выполнять команду,
    /// даже если код возврата нулевой.
    /// </summary>
    public static bool LooksLikeFatalToolError(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.StartsWith("[ERROR]", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("usage: adb shell content", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("usage: content", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Contains("Binding not well formed", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Error while accessing provider", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Строки вывода без пустых и без учёта CR.</summary>
    public IReadOnlyList<string> Lines =>
        Output.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToImmutableArray();

    public string Trimmed => Output.Trim();

    /// <summary>Создаёт неуспешный результат с описанием проблемы.</summary>
    public static ShellResult Failure(string command, string message) =>
        new(command, string.Empty, 1, message);

    /// <summary>
    /// true, если текст вывода содержит типовые маркеры ошибок Android.
    /// Эвристика нужна потому, что "legacy" shell-протокол ADB не возвращает код выхода.
    /// </summary>
    public static bool LooksLikeError(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            foreach (var marker in ErrorMarkers)
            {
                if (trimmed.Equals(marker, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (trimmed.StartsWith(marker, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Бросает исключение, если команда завершилась неуспешно.</summary>
    public ShellResult ThrowIfFailed()
    {
        if (Success)
        {
            return this;
        }

        var details = string.IsNullOrWhiteSpace(Error) ? Output.Trim() : Error.Trim();
        if (details.Length > 800)
        {
            details = details[..800] + "…";
        }

        throw new DeviceCommandException(Command, ExitCode, details);
    }

    public override string ToString() =>
        $"`{Command}` → exit={ExitCode?.ToString() ?? "?"}{(Success ? string.Empty : " (FAILED)")}";
}

/// <summary>Ошибка выполнения команды на устройстве.</summary>
public class DeviceCommandException : Exception
{
    public DeviceCommandException(string command, int? exitCode, string details)
        : base(Build(command, exitCode, details))
    {
        Command = command;
        ExitCode = exitCode;
        Details = details;
    }

    public string Command { get; }

    public int? ExitCode { get; }

    public string Details { get; }

    private static string Build(string command, int? exitCode, string details) =>
        string.IsNullOrWhiteSpace(details)
            ? Localization.Loc.T("Команда на устройстве завершилась с ошибкой ({0}): {1}",
                exitCode?.ToString() ?? "?", command)
            : Localization.Loc.T("Команда на устройстве завершилась с ошибкой ({0}): {1}", 
                exitCode?.ToString() ?? "?", command) + Environment.NewLine + details;
}

/// <summary>Часть полей не удалось сохранить, остальные записаны.</summary>
public class ContactSaveException : Exception
{
    public ContactSaveException(string message, IReadOnlyList<string> failures)
        : base(message)
    {
        Failures = failures;
    }

    /// <summary>Описания полей, которые не сохранились.</summary>
    public IReadOnlyList<string> Failures { get; }
}

/// <summary>Соединение с устройством потеряно.</summary>
public class DeviceConnectionException : Exception
{
    public DeviceConnectionException(string message)
        : base(message)
    {
    }

    public DeviceConnectionException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
