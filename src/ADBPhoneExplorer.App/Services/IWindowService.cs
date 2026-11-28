using ADBPhoneExplorer.Core.Models;

namespace ADBPhoneExplorer.App.Services;

/// <summary>What the user did in the contact card.</summary>
public enum ContactCardAction
{
    /// <summary>Simply closed it.</summary>
    None,

    /// <summary>Pressed "Edit" — the editor needs to be opened.</summary>
    Edit,

    /// <summary>Pressed "Write SMS" — the message window needs to be opened.</summary>
    SendSms,

    /// <summary>The card data changed (for example, a photo was saved) — the list needs to be refreshed.</summary>
    Changed
}

/// <summary>Opening tool windows. Implemented by the presentation layer.</summary>
public interface IWindowService
{
    /// <summary>Contact editor window. Returns <c>true</c> if the contact was saved.</summary>
    Task<bool> ShowContactEditorAsync(Contact contact, bool isNew);

    /// <summary>Settings window. Returns <c>true</c> if the settings were saved.</summary>
    Task<bool> ShowSettingsAsync();

    Task ShowDeviceInfoAsync();

    Task ShowDiagnosticsAsync();

    Task ShowCommandLogAsync();

    Task ShowMultiSyncAsync();

    Task ShowAboutAsync();

    /// <summary>
    /// Contact card. Returns the user's action; the related windows
    /// (editor, SMS) are opened by the caller — that way there are no nested
    /// modal dialogs, which Avalonia does not display.
    /// </summary>
    Task<ContactCardAction> ShowContactCardAsync(Contact contact);

    /// <summary>"Write SMS" window (number and, if needed, ready-made text).</summary>
    Task ShowSmsComposeAsync(string contactName, string number, string? initialText = null);

    /// <summary>Phone file browser.</summary>
    Task ShowFileBrowserAsync();

    /// <summary>
    /// "New event" window. Returns <c>true</c> if the event was added to the phone.
    /// </summary>
    Task<bool> ShowAddEventAsync(DateTime date);

    /// <summary>Opens a link in the default browser (for example, the platform-tools download).</summary>
    Task OpenUrlAsync(string url);
}

/// <summary>Stub implementation (used in the screenshot tool and in tests).</summary>
public sealed class NullWindowService : IWindowService
{
    public Task<bool> ShowContactEditorAsync(Contact contact, bool isNew) => Task.FromResult(false);

    public Task<bool> ShowSettingsAsync() => Task.FromResult(false);

    public Task ShowDeviceInfoAsync() => Task.CompletedTask;

    public Task ShowDiagnosticsAsync() => Task.CompletedTask;

    public Task ShowCommandLogAsync() => Task.CompletedTask;

    public Task ShowMultiSyncAsync() => Task.CompletedTask;

    public Task ShowAboutAsync() => Task.CompletedTask;

    public Task<ContactCardAction> ShowContactCardAsync(Contact contact) =>
        Task.FromResult(ContactCardAction.None);

    public Task ShowSmsComposeAsync(string contactName, string number, string? initialText = null) =>
        Task.CompletedTask;

    public Task ShowFileBrowserAsync() => Task.CompletedTask;

    public Task<bool> ShowAddEventAsync(DateTime date) => Task.FromResult(false);

    public Task OpenUrlAsync(string url) => Task.CompletedTask;
}
