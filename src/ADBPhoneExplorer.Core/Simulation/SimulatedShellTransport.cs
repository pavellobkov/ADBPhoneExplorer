using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Settings;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Simulation;

/// <summary>
/// Транспорт «демо-устройства»: все команды обрабатываются встроенным симулятором.
/// Позволяет работать с приложением без телефона и проверять логику в автотестах.
/// </summary>
public sealed class SimulatedShellTransport : IDeviceTransport
{
    private readonly SimulatedPhone _phone;
    private readonly bool _simulateLatency;

    public SimulatedShellTransport(SimulatedPhone? phone = null, bool simulateLatency = true)
    {
        _phone = phone ?? new SimulatedPhone();
        _simulateLatency = simulateLatency;
        DisplayName = _phone.Model;
    }

    /// <summary>Симулятор, которым управляет транспорт — доступен тестам.</summary>
    public SimulatedPhone Phone => _phone;

    public string DisplayName { get; }

    public ConnectionKind Kind => ConnectionKind.Demo;

    public bool IsConnected { get; private set; }

    public event EventHandler<string>? ConnectionLost;

    public async Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (_simulateLatency)
        {
            await Task.Delay(120, cancellationToken).ConfigureAwait(false);
        }

        IsConnected = true;
        return true;
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        IsConnected = false;
        return Task.CompletedTask;
    }

    public async Task<ShellResult> ExecuteAsync(string command, CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
        {
            ConnectionLost?.Invoke(this, Loc.T("Демо-устройство отключено."));
            throw new DeviceConnectionException(Loc.T("Демо-устройство не подключено."));
        }

        if (_simulateLatency)
        {
            // Небольшая задержка делает поведение похожим на реальный ADB.
            await Task.Delay(2, cancellationToken).ConfigureAwait(false);
        }

        return _phone.Execute(command);
    }

    /// <summary>В демо-режиме «загрузка на телефон» копирует файл в виртуальную ФС.</summary>
    public Task PushFileAsync(string localPath, string remotePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(localPath))
        {
            throw new FileNotFoundException(Loc.T("Файл не найден: {0}", localPath), localPath);
        }

        File.Copy(localPath, _phone.DevicePath(remotePath), overwrite: true);
        return Task.CompletedTask;
    }

    /// <summary>В демо-режиме «скачивание» копирует файл из виртуальной ФС.</summary>
    public Task PullFileAsync(string remotePath, string localPath, CancellationToken cancellationToken = default)
    {
        var source = _phone.DevicePath(remotePath);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException(Loc.T("Файл не найден на устройстве: {0}", remotePath), remotePath);
        }

        var directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.Copy(source, localPath, overwrite: true);
        return Task.CompletedTask;
    }

    /// <summary>Каталог «файловой системы» телефона в демо-режиме.</summary>
    public Task<IReadOnlyList<RemoteFileEntry>> ListDirectoryAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var directory = new DirectoryInfo(_phone.DevicePath(path));
        var result = new List<RemoteFileEntry>();

        if (!directory.Exists)
        {
            return Task.FromResult<IReadOnlyList<RemoteFileEntry>>(result);
        }

        foreach (var item in directory.EnumerateFileSystemInfos())
        {
            result.Add(new RemoteFileEntry
            {
                Path = path.TrimEnd('/') + "/" + item.Name,
                Name = item.Name,
                IsDirectory = item is DirectoryInfo,
                Size = item is FileInfo file ? file.Length : 0,
                Modified = item.LastWriteTimeUtc
            });
        }

        return Task.FromResult<IReadOnlyList<RemoteFileEntry>>(result
            .OrderByDescending(entry => entry.IsDirectory)
            .ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList());
    }

    /// <summary>Удаление файла или каталога в демо-режиме.</summary>
    public Task DeletePathAsync(string path, bool recursive, CancellationToken cancellationToken = default)
    {
        var target = _phone.DevicePath(path);
        if (Directory.Exists(target))
        {
            if (recursive)
            {
                Directory.Delete(target, recursive: true);
            }
            else
            {
                Directory.Delete(target);
            }
        }
        else if (File.Exists(target))
        {
            File.Delete(target);
        }

        return Task.CompletedTask;
    }

    /// <summary>Создание каталога в демо-режиме.</summary>
    public Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_phone.DevicePath(path));
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        IsConnected = false;
        return ValueTask.CompletedTask;
    }
}

/// <summary>Создаёт транспорт под выбранный способ подключения.</summary>
public static class DeviceTransportFactory
{
    public static IDeviceTransport Create(ConnectionSettings settings) => settings.Mode switch
    {
        ConnectionMode.Demo => new SimulatedShellTransport(new SimulatedPhone(), simulateLatency: false),
        _ => new Adb.AdbShellTransport(settings)
    };

    /// <summary>Создаёт транспорт демо-режима (используется кнопкой «Попробовать без телефона»).</summary>
    public static IDeviceTransport CreateDemo() => new SimulatedShellTransport(new SimulatedPhone(), simulateLatency: false);
}
