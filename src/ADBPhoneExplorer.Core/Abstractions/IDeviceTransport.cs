using System.Collections.Immutable;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Abstractions;

/// <summary>How the application talks to the phone.</summary>
public enum ConnectionKind
{
    /// <summary>USB connection through the ADB server (port 5037).</summary>
    Usb,

    /// <summary>ADB over Wi-Fi (<c>adb tcpip</c> / <c>adb connect host:port</c>).</summary>
    TcpIp,

    /// <summary>Built-in phone simulator — works without a real device.</summary>
    Demo
}

/// <summary>
/// Transport able to execute shell commands on an Android device.
/// Implementations: <c>AdbShellTransport</c> (AdvancedSharpAdbClient) and <c>SimulatedShellTransport</c> (demo mode).
/// </summary>
public interface IDeviceTransport : IAsyncDisposable
{
    /// <summary>Human-readable device name, e.g. "Samsung Galaxy S12".</summary>
    string DisplayName { get; }

    /// <summary>Connection kind (USB / Wi-Fi / demo).</summary>
    ConnectionKind Kind { get; }

    /// <summary>Whether the device is connected right now.</summary>
    bool IsConnected { get; }

    /// <summary>Raised when the connection to the device is lost.</summary>
    event EventHandler<string>? ConnectionLost;

    /// <summary>Establishes the connection. Returns <c>true</c> on success.</summary>
    Task<bool> ConnectAsync(CancellationToken cancellationToken = default);

    /// <summary>Closes the connection.</summary>
    Task DisconnectAsync(CancellationToken cancellationToken = default);

    /// <summary>Executes a shell command on the device and returns the result.</summary>
    Task<ShellResult> ExecuteAsync(string command, CancellationToken cancellationToken = default);

    /// <summary>Copies a local file to the device (adb push).</summary>
    Task PushFileAsync(string localPath, string remotePath, CancellationToken cancellationToken = default);

    /// <summary>Copies a file from the device to the computer (adb pull).</summary>
    Task PullFileAsync(string remotePath, string localPath, CancellationToken cancellationToken = default);

    /// <summary>List of directory entries on the device (for the file browser).</summary>
    Task<IReadOnlyList<RemoteFileEntry>> ListDirectoryAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Deletes a file or directory on the device.</summary>
    Task DeletePathAsync(string path, bool recursive, CancellationToken cancellationToken = default);

    /// <summary>Creates a directory on the device.</summary>
    Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default);
}

/// <summary>An entry of the phone's file system.</summary>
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

/// <summary>Result of a shell command on the device.</summary>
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

    /// <summary>The command that was executed (useful for the log).</summary>
    public string Command { get; }

    /// <summary>Command stdout (for adb shell stderr is merged into stdout).</summary>
    public string Output { get; }

    /// <summary>stderr, if the transport keeps it separate.</summary>
    public string Error { get; }

    /// <summary>Exit code, when known to the transport.</summary>
    public int? ExitCode { get; }

    /// <summary>Whether the command succeeded. With an unknown exit code a text heuristic is used.</summary>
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
                // Empty output with an unknown exit code: for content commands this is normal
                // only for update/delete, which print "Updated: 0"/"Deleted: 0" — i.e. not empty.
                return ExitCode is 0;
            }

            // IMPORTANT: on some firmware (Samsung) the content tool prints "[ERROR] …"
            // and "usage: …" while returning exit code 0. That is why the text is always checked.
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
    /// Explicit signs that the phone-side tool refused to execute the command
    /// even though the exit code is zero.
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

    /// <summary>Output lines without empty ones and without CR.</summary>
    public IReadOnlyList<string> Lines =>
        Output.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToImmutableArray();

    public string Trimmed => Output.Trim();

    /// <summary>Creates a failed result with a problem description.</summary>
    public static ShellResult Failure(string command, string message) =>
        new(command, string.Empty, 1, message);

    /// <summary>
    /// true when the output contains typical Android error markers.
    /// The heuristic exists because the "legacy" ADB shell protocol does not return an exit code.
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

    /// <summary>Throws when the command did not succeed.</summary>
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

/// <summary>A command failed on the device.</summary>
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

/// <summary>Some fields could not be saved while the rest were written.</summary>
public class ContactSaveException : Exception
{
    public ContactSaveException(string message, IReadOnlyList<string> failures)
        : base(message)
    {
        Failures = failures;
    }

    /// <summary>Descriptions of the fields that were not saved.</summary>
    public IReadOnlyList<string> Failures { get; }
}

/// <summary>The connection to the device is lost.</summary>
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
