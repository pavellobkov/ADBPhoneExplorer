using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Services;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>A "quick jump" item in the file browser.</summary>
public sealed record FileShortcut(string Path, string Title);

/// <summary>The view model of the phone file browser (the MPE "File browser" equivalent).</summary>
public sealed partial class FileBrowserViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public FileBrowserViewModel(AppServices services)
    {
        _services = services;

        Shortcuts = new ObservableCollection<FileShortcut>(
            FileBrowserService.Shortcuts.Select(item => new FileShortcut(item.Path, item.Title)));
    }

    public ObservableCollection<RemoteFileEntry> Entries { get; } = new();

    public ObservableCollection<FileShortcut> Shortcuts { get; }

    private bool _storageShortcutsLoaded;

    public event EventHandler? CloseRequested;

    [ObservableProperty]
    private string _currentPath = "/sdcard";

    [ObservableProperty]
    private RemoteFileEntry? _selectedEntry;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    public bool IsConnected => _services.Session.Files is not null;

    /// <summary>Loads the directory.</summary>
    [RelayCommand]
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        var files = _services.Session.Files;
        if (files is null)
        {
            StatusText = Loc.T("Нет соединения с телефоном.");
            Entries.Clear();
            return;
        }

        await EnsureStorageShortcutsAsync(files, cancellationToken).ConfigureAwait(true);

        IsBusy = true;
        try
        {
            var entries = await files.ListAsync(CurrentPath, cancellationToken).ConfigureAwait(true);
            Entries.Clear();
            foreach (var entry in entries)
            {
                Entries.Add(entry);
            }

            StatusText = Loc.T("Файлов и папок: {0}", Entries.Count);
            SelectedEntry = null;
            OnPropertyChanged(nameof(IsConnected));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusText = Loc.T("Ошибка чтения каталога: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Adds the storage sections to the quick jump, including the SD card (if present).</summary>
    private async Task EnsureStorageShortcutsAsync(
        FileBrowserService files,
        CancellationToken cancellationToken)
    {
        if (_storageShortcutsLoaded)
        {
            return;
        }

        _storageShortcutsLoaded = true;

        try
        {
            var storage = await files.ListAsync("/storage", cancellationToken).ConfigureAwait(true);
            foreach (var entry in storage.Where(entry => entry.IsDirectory))
            {
                if (entry.Name is "emulated" or "self")
                {
                    continue;
                }

                if (Shortcuts.Any(item => item.Path == entry.Path))
                {
                    continue;
                }

                // Removable media: the label usually equals the card's serial number.
                Shortcuts.Add(new FileShortcut(entry.Path, Loc.T("Карта памяти ({0})", entry.Name)));
            }

            if (Shortcuts.All(item => item.Path != "/storage/emulated/0"))
            {
                Shortcuts.Add(new FileShortcut("/storage/emulated/0", "Internal storage (0)"));
            }
        }
        catch (Exception)
        {
            // The firmware may not allow reading /storage — then the standard shortcuts remain.
        }
    }

    /// <summary>Navigate into a directory.</summary>
    [RelayCommand]
    public async Task NavigateAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        CurrentPath = path.TrimEnd('/');
        if (CurrentPath.Length == 0)
        {
            CurrentPath = "/";
        }

        await LoadAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task GoUpAsync()
    {
        var parent = CurrentPath.TrimEnd('/');
        var index = parent.LastIndexOf('/');
        var target = index <= 0 ? "/" : parent[..index];
        await NavigateAsync(target).ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task OpenAsync()
    {
        if (SelectedEntry is null)
        {
            return;
        }

        if (SelectedEntry.IsDirectory)
        {
            await NavigateAsync(SelectedEntry.Path).ConfigureAwait(true);
        }
    }

    /// <summary>Downloads the selected file to the computer.</summary>
    [RelayCommand]
    private async Task DownloadAsync()
    {
        var files = _services.Session.Files;
        if (files is null || SelectedEntry is null)
        {
            StatusText = Loc.T("Выберите файл для скачивания.");
            return;
        }

        if (SelectedEntry.IsDirectory)
        {
            StatusText = Loc.T("Скачивание папок пока не поддерживается — выберите файл.");
            return;
        }

        var localDirectory = await _services.Dialogs
            .PickSaveFileAsync(Loc.T("Сохранить файл с телефона"), SelectedEntry.Name,
                Loc.T("Все файлы"), "*")
            .ConfigureAwait(true);

        if (localDirectory is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var directory = Path.GetDirectoryName(localDirectory) ?? Path.GetTempPath();
            await _services.Session.Transport!.PullFileAsync(SelectedEntry.Path, localDirectory).ConfigureAwait(true);
            StatusText = Loc.T("Файл сохранён: {0}", localDirectory);
            _ = directory;
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Ошибка скачивания: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Uploads a file from the computer into the current directory.</summary>
    [RelayCommand]
    private async Task UploadAsync()
    {
        var files = _services.Session.Files;
        if (files is null)
        {
            StatusText = Loc.T("Нет соединения с телефоном.");
            return;
        }

        var localPath = await _services.Dialogs
            .PickOpenFileAsync(Loc.T("Выберите файл для загрузки"), Loc.T("Все файлы"), new[] { "*" })
            .ConfigureAwait(true);

        if (localPath is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await files.UploadAsync(localPath, CurrentPath).ConfigureAwait(true);
            StatusText = Loc.T("Файл загружен: {0}", Path.GetFileName(localPath));
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Ошибка загрузки: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Deletes the selected file or folder.</summary>
    [RelayCommand]
    private async Task DeleteAsync()
    {
        var files = _services.Session.Files;
        if (files is null || SelectedEntry is null)
        {
            return;
        }

        var confirmed = await _services.Dialogs.ConfirmAsync(Loc.T("Удаление"),
            Loc.T("Удалить «{0}» с телефона?", SelectedEntry.Name),
            Loc.T("Удалить"), Loc.T("Отмена")).ConfigureAwait(true);

        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await files.DeleteAsync(SelectedEntry).ConfigureAwait(true);
            StatusText = Loc.T("Удалено: {0}", SelectedEntry.Name);
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Ошибка удаления: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Creates a folder in the current directory.</summary>
    [RelayCommand]
    private async Task CreateFolderAsync()
    {
        var files = _services.Session.Files;
        if (files is null)
        {
            return;
        }

        var name = Loc.T("Новая папка");
        try
        {
            await files.CreateFolderAsync(CurrentPath, name).ConfigureAwait(true);
            StatusText = Loc.T("Создана папка: {0}", name);
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Ошибка создания папки: {0}", ex.Message);
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);
}
