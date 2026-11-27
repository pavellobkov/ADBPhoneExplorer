using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.DeviceCommands;
using AdvancedSharpAdbClient.Models;
using AdvancedSharpAdbClient.Receivers;
using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Settings;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Adb;

/// <summary>
/// Транспорт поверх <c>AdvancedSharpAdbClient</c>: выполняет shell-команды на устройстве
/// через ADB-сервер, не вызывая <c>adb</c> как внешний процесс для каждой команды.
/// </summary>
public sealed class AdbShellTransport : IDeviceTransport
{
    private const string ExitCodeMarker = "__MPE_RC__";

    private static readonly Regex ExitCodeRegex =
        new(ExitCodeMarker + @"(?<code>-?\d+)", RegexOptions.Compiled);

    private readonly IAdbClient _client;
    private readonly IAdbServer _server;
    private readonly string _adbPath;
    private readonly string? _requestedSerial;
    private readonly string _host;
    private readonly int _port;
    private readonly bool _isWifi;
    private readonly TimeSpan _timeout;

    private DeviceData? _device;
    private string _displayName = "Android";

    public AdbShellTransport(
        ConnectionSettings settings,
        IAdbClient? client = null,
        IAdbServer? server = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        _isWifi = settings.Mode == ConnectionMode.Wifi;
        _host = string.IsNullOrWhiteSpace(settings.WifiHost) ? "127.0.0.1" : settings.WifiHost.Trim();
        _port = settings.WifiPort <= 0 ? 5555 : settings.WifiPort;
        _requestedSerial = string.IsNullOrWhiteSpace(settings.DeviceSerial) ? null : settings.DeviceSerial.Trim();
        _adbPath = ResolveAdbPath(settings.AdbPath);
        _timeout = TimeSpan.FromSeconds(Math.Clamp(settings.CommandTimeoutSeconds, 5, 600));

        _client = client ?? new AdbClient();
        _server = server ?? AdbServer.Instance;
    }

    public string DisplayName => _displayName;

    public ConnectionKind Kind => _isWifi ? ConnectionKind.TcpIp : ConnectionKind.Usb;

    public bool IsConnected => _device is not null && _device.State == DeviceState.Online;

    public string? Serial => _device?.Serial;

    public event EventHandler<string>? ConnectionLost;

    /// <summary>Последний IShellOutputReceiver не нужен снаружи — но полезно для диагностики.</summary>
    public string? LastRawOutput { get; private set; }

    public async Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            return await ConnectCoreAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new DeviceConnectionException(
                Loc.T("Таймаут выполнения команды ({0} с).", _timeout.TotalSeconds.ToString("0")), ex);
        }
    }

    private async Task<bool> ConnectCoreAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // 1. Стартуем ADB-сервер (или переиспользуем уже запущенный).
        try
        {
            await _server.StartServerAsync(_adbPath, false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new DeviceConnectionException(
                Loc.T("Не удалось запустить ADB-сервер ({0}). Проверьте, что установлен пакет adb. {1}", _adbPath, ex.Message), ex);
        }

        // Если выбран телефон по адресу host:port (например, из списка устройств), сначала
        // подключаемся к нему по TCP — даже в режиме USB: так «переключение телефона»
        // работает и для Wi-Fi-устройства.
        if (!_isWifi && _requestedSerial is { } serial && serial.Contains(':', StringComparison.Ordinal))
        {
            var separator = serial.LastIndexOf(':');
            var tcpHost = serial[..separator];
            if (int.TryParse(serial[(separator + 1)..], out var tcpPort) && tcpPort > 0
                && tcpHost is not ("localhost" or "127.0.0.1"))
            {
                try
                {
                    await _client.ConnectAsync(tcpHost, tcpPort, cancellationToken).ConfigureAwait(false);
                    await Task.Delay(300, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception) when (!cancellationToken.IsCancellationRequested)
                {
                    // Устройство могло быть уже подключено — продолжаем поиск в списке.
                }
            }
        }

        // 2. Для Wi-Fi сначала подключаемся к устройству по TCP.
        if (_isWifi)
        {
            try
            {
                await _client.ConnectAsync(_host, _port, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new DeviceConnectionException(
                    Loc.T("adb connect {0}:{1} не удался. Включите отладку по Wi-Fi. {2}", _host, _port, ex.Message), ex);
            }

            // Дадим устройству время появиться в списке.
            await Task.Delay(400, cancellationToken).ConfigureAwait(false);
        }

        // 3. Ищем устройство.
        var devices = await _client.GetDevicesAsync(cancellationToken).ConfigureAwait(false);
        var list = devices.ToList();

        var device = _requestedSerial is null
            ? list.FirstOrDefault(d => d.State == DeviceState.Online)
            : list.FirstOrDefault(d => d.Serial == _requestedSerial);

        if (device is null || device.State != DeviceState.Online)
        {
            _device = null;
            if (list.Count == 0)
            {
                throw new DeviceConnectionException(Loc.T(
                    "Устройство не найдено. Подключите телефон по USB, включите отладку по USB и подтвердите запрос на компьютере."));
            }

            var states = string.Join(", ", list.Select(d => $"{d.Serial}={d.State}"));
            throw new DeviceConnectionException(
                Loc.T("Нет устройства в состоянии online. Найдено: {0}.", states) + " " +
                (list.Any(d => d.State == DeviceState.Unauthorized)
                    ? Loc.T("Разрешите отладку на экране телефона.")
                    : Loc.T("Проверьте подключение.")));
        }

        _device = device;

        // 4. Определяем человекочитаемое имя устройства.
        try
        {
            var model = await TryReadPropAsync("ro.product.model", device, cancellationToken).ConfigureAwait(false);
            var manufacturer = await TryReadPropAsync("ro.product.manufacturer", device, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            _displayName = BuildDisplayName(manufacturer, model, device.Model, device.Serial);
            return true;
        }
        catch
        {
            if (ReferenceEquals(_device, device))
            {
                _device = null;
            }

            throw;
        }
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        _device = null;
        return Task.CompletedTask;
    }

    public async Task<ShellResult> ExecuteAsync(string command, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsConnected)
        {
            // Пробуем молча переподключиться один раз.
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
        }

        var device = _device ?? throw new DeviceConnectionException(Loc.T("Устройство не подключено."));
        return await ExecuteAsync(command, device, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ShellResult> ExecuteAsync(string command, DeviceData device, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(_timeout);

        // Legacy shell-протокол не возвращает код выхода, поэтому дописываем его маркером в вывод.
        var wrapped = command + "; echo " + ExitCodeMarker + "$?";

        var receiver = new LineCollector();
        try
        {
            await _client.ExecuteRemoteCommandAsync(wrapped, device, receiver, Encoding.UTF8, timeoutSource.Token)
                .ConfigureAwait(false);
            timeoutSource.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeoutSource.IsCancellationRequested)
        {
            return ShellResult.Failure(command, Loc.T("Таймаут выполнения команды ({0} с).", _timeout.TotalSeconds.ToString("0")));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _device = null;
            ConnectionLost?.Invoke(this, ex.Message);
            throw new DeviceConnectionException(Loc.T("Соединение с устройством потеряно: {0}", ex.Message), ex);
        }

        var text = receiver.Text;
        LastRawOutput = text;

        int? exitCode = null;
        var match = ExitCodeRegex.Match(text);
        if (match.Success)
        {
            if (int.TryParse(match.Groups["code"].Value, out var code))
            {
                exitCode = code;
            }

            text = ExitCodeRegex.Replace(text, string.Empty);
        }

        // Убираем пустые строки, оставшиеся после вырезания маркера.
        text = text.TrimEnd();
        return new ShellResult(command, text, exitCode);
    }

    /// <summary>Копирует файл на устройство через синхронизационный протокол ADB.</summary>
    public async Task PushFileAsync(string localPath, string remotePath, CancellationToken cancellationToken = default)
    {
        var device = _device ?? throw new DeviceConnectionException(Loc.T("Устройство не подключено."));
        if (!File.Exists(localPath))
        {
            throw new FileNotFoundException(Loc.T("Файл не найден: {0}", localPath), localPath);
        }

        using var sync = device.CreateSyncService();
        using var stream = File.OpenRead(localPath);
        await sync.PushAsync(
            stream,
            remotePath,
            UnixFileStatus.Regular | UnixFileStatus.UserRead | UnixFileStatus.UserWrite,
            DateTimeOffset.UtcNow,
            null,
            true,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Забирает файл с устройства.</summary>
    public async Task PullFileAsync(string remotePath, string localPath, CancellationToken cancellationToken = default)
    {
        var device = _device ?? throw new DeviceConnectionException(Loc.T("Устройство не подключено."));

        var directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var sync = device.CreateSyncService();
        await using var stream = File.Create(localPath);
        await sync.PullAsync(remotePath, stream, null, true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Читает каталог устройства через синхронизационный протокол ADB.</summary>
    public async Task<IReadOnlyList<RemoteFileEntry>> ListDirectoryAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var device = _device ?? throw new DeviceConnectionException(Loc.T("Устройство не подключено."));

        using var sync = device.CreateSyncService();
        var entries = new List<RemoteFileEntry>();

        await foreach (var item in sync.GetDirectoryAsyncListingEx(path, cancellationToken).ConfigureAwait(false))
        {
            var name = item.Path.Split('/').LastOrDefault(segment => segment.Length > 0) ?? item.Path;
            if (name is "." or "..")
            {
                continue;
            }

            entries.Add(new RemoteFileEntry
            {
                Path = item.Path,
                Name = name,
                IsDirectory = item.FileMode.HasFlag(UnixFileStatus.Directory),
                Size = (long)item.Size,
                Modified = item.ModifiedTime
            });
        }

        return entries
            .OrderByDescending(entry => entry.IsDirectory)
            .ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Удаляет файл или каталог (командой на устройстве).</summary>
    public async Task DeletePathAsync(string path, bool recursive, CancellationToken cancellationToken = default)
    {
        var command = "rm " + (recursive ? "-rf " : "-f ") + ShellQuote.QuoteIfNeeded(path);
        var result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        result.ThrowIfFailed();
    }

    /// <summary>Создаёт каталог на устройстве.</summary>
    public async Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default)
    {
        var result = await ExecuteAsync("mkdir -p " + ShellQuote.QuoteIfNeeded(path), cancellationToken)
            .ConfigureAwait(false);
        result.ThrowIfFailed();
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
    }

    private async Task<string?> TryReadPropAsync(string property, DeviceData device, CancellationToken cancellationToken)
    {
        var result = await ExecuteAsync("getprop " + property, device, cancellationToken).ConfigureAwait(false);
        return result.Success ? result.Output.Trim() : null;
    }

    private static string BuildDisplayName(params string?[] candidates)
    {
        var manufacturer = candidates.ElementAtOrDefault(0)?.Trim();
        var parts = candidates.Skip(1)
            .Select(c => c?.Trim())
            .Where(c => !string.IsNullOrWhiteSpace(c) && c != "?" && c != "unknown")
            .ToList();

        foreach (var part in parts)
        {
            if (!string.IsNullOrWhiteSpace(manufacturer) &&
                !part!.StartsWith(manufacturer, StringComparison.OrdinalIgnoreCase))
            {
                return manufacturer + " " + part;
            }

            return part!;
        }

        return "Android";
    }

    /// <summary>
    /// Ищет исполняемый файл adb: настройка → PATH → типовые пути Linux/Windows.
    /// </summary>
    public static string ResolveAdbPath(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        var executable = OperatingSystem.IsWindows() ? "adb.exe" : "adb";
        var pathVariable = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory.Trim(), executable);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new[]
        {
            "/usr/bin/adb",
            "/usr/local/bin/adb",
            "/usr/lib/android-sdk/platform-tools/adb",
            "/opt/android-sdk/platform-tools/adb",
            Path.Combine(home, "Android", "Sdk", "platform-tools", executable),
            Path.Combine(home, "Android", "platform-tools", executable),
            Path.Combine(home, "Library", "Android", "sdk", "platform-tools", executable),
            @"C:\platform-tools\adb.exe",
            @"C:\Android\platform-tools\adb.exe"
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return executable;
    }

    /// <summary>Проверяет, что adb доступен и его версия читается.</summary>
    public static async Task<string?> ProbeAdbVersionAsync(string adbPath, CancellationToken cancellationToken = default)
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
            var firstLine = output.Split('\n').FirstOrDefault(l => l.Contains("Android Debug Bridge"));
            return firstLine?.Trim();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Список подключённых устройств — для выпадающего списка в настройках.</summary>
    public static async Task<IReadOnlyList<(string Serial, string State, string? Model)>> ListDevicesAsync(
        string? adbPath = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var client = new AdbClient();
            var devices = await client.GetDevicesAsync(cancellationToken).ConfigureAwait(false);
            return devices
                .Select(d => (d.Serial, d.State.ToString(), (string?)d.Model))
                .ToList();
        }
        catch (Exception)
        {
            return Array.Empty<(string, string, string?)>();
        }
    }

    /// <summary>
    /// Собирает вывод adb shell построчно.
    /// </summary>
    private sealed class LineCollector : IShellOutputReceiver
    {
        private readonly StringBuilder _buffer = new();

        public string Text => _buffer.ToString();

        public Task<bool> AddOutputAsync(string line, CancellationToken cancellationToken)
        {
            _buffer.AppendLine(line);
            return Task.FromResult(true);
        }

        public bool AddOutput(string line)
        {
            _buffer.AppendLine(line);
            return true;
        }

        public Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Flush()
        {
        }
    }
}
