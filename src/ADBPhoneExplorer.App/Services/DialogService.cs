using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ADBPhoneExplorer.App.Views;

namespace ADBPhoneExplorer.App.Services;

/// <summary>Реализация диалогов на основе окон Avalonia.</summary>
public sealed class DialogService : IDialogService
{
    public Window? Owner { get; set; }

    public async Task<bool> ConfirmAsync(string title, string message, string okText = "OK", string cancelText = "Отмена")
    {
        var dialog = new MessageDialog(title, message, okText, cancelText, "question");
        if (Owner is null)
        {
            dialog.Show();
            return false;
        }

        return await dialog.ShowDialog<bool>(Owner).ConfigureAwait(true);
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new MessageDialog(title, message, "OK", null, "info");
        await ShowAsync(dialog).ConfigureAwait(true);
    }

    public async Task ShowErrorAsync(string title, string message)
    {
        // Каждую ошибку сохраняем в журнал: её можно скопировать или переслать текстом.
        ErrorLog.Record(title, message);

        var dialog = new MessageDialog(title, message, "Понятно", null, "error");
        await ShowAsync(dialog).ConfigureAwait(true);
    }

    public async Task<string?> PickSaveFileAsync(string title, string suggestedName, string filterName, string extension)
    {
        var storage = Owner is null ? null : TopLevel.GetTopLevel(Owner)?.StorageProvider;
        if (storage is null)
        {
            return null;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = new[]
            {
                new FilePickerFileType(filterName) { Patterns = new[] { "*." + extension } }
            }
        }).ConfigureAwait(true);

        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickOpenFileAsync(string title, string filterName, string[] extensions)
    {
        var storage = Owner is null ? null : TopLevel.GetTopLevel(Owner)?.StorageProvider;
        if (storage is null)
        {
            return null;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(filterName)
                {
                    Patterns = extensions.Select(e => "*." + e).ToArray()
                }
            }
        }).ConfigureAwait(true);

        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private async Task ShowAsync(Window dialog)
    {
        if (Owner is null)
        {
            dialog.Show();
            return;
        }

        await dialog.ShowDialog(Owner).ConfigureAwait(true);
    }
}
