using Avalonia.Controls;

namespace ADBPhoneExplorer.App.Services;

/// <summary>Dialog abstraction so that ViewModels do not depend on windows.</summary>
public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string message, string okText = "OK", string cancelText = "Отмена");

    Task ShowMessageAsync(string title, string message);

    Task ShowErrorAsync(string title, string message);

    Task<string?> PickSaveFileAsync(string title, string suggestedName, string filterName, string extension);

    Task<string?> PickOpenFileAsync(string title, string filterName, string[] extensions);

    /// <summary>The window that modal dialogs are attached to.</summary>
    Window? Owner { get; set; }
}

/// <summary>Stub for cases when the window has not been created yet (for example, in tests).</summary>
public sealed class NullDialogService : IDialogService
{
    public Window? Owner { get; set; }

    public Task<bool> ConfirmAsync(string title, string message, string okText = "OK", string cancelText = "Отмена") =>
        Task.FromResult(true);

    public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;

    public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;

    public Task<string?> PickSaveFileAsync(string title, string suggestedName, string filterName, string extension) =>
        Task.FromResult<string?>(null);

    public Task<string?> PickOpenFileAsync(string title, string filterName, string[] extensions) =>
        Task.FromResult<string?>(null);
}
