using ADBPhoneExplorer.Core.Models;

namespace ADBPhoneExplorer.App.Services;

/// <summary>Что пользователь сделал в карточке контакта.</summary>
public enum ContactCardAction
{
    /// <summary>Просто закрыл.</summary>
    None,

    /// <summary>Нажал «Изменить» — нужно открыть редактор.</summary>
    Edit,

    /// <summary>Нажал «Написать SMS» — нужно открыть окно сообщения.</summary>
    SendSms,

    /// <summary>Данные карточки изменились (например, записано фото) — список нужно обновить.</summary>
    Changed
}

/// <summary>Открытие окон-инструментов. Реализуется слоем представления.</summary>
public interface IWindowService
{
    /// <summary>Окно редактирования контакта. Возвращает <c>true</c>, если контакт был сохранён.</summary>
    Task<bool> ShowContactEditorAsync(Contact contact, bool isNew);

    /// <summary>Окно настроек. Возвращает <c>true</c>, если настройки были сохранены.</summary>
    Task<bool> ShowSettingsAsync();

    Task ShowDeviceInfoAsync();

    Task ShowDiagnosticsAsync();

    Task ShowCommandLogAsync();

    Task ShowMultiSyncAsync();

    Task ShowAboutAsync();

    /// <summary>
    /// Карточка контакта. Возвращает действие пользователя; связанные окна
    /// (редактор, SMS) открывает вызывающая сторона — так не возникает вложенных
    /// модальных диалогов, которые Avalonia не показывает.
    /// </summary>
    Task<ContactCardAction> ShowContactCardAsync(Contact contact);

    /// <summary>Окно «Написать SMS» (номер и, при необходимости, готовый текст).</summary>
    Task ShowSmsComposeAsync(string contactName, string number, string? initialText = null);

    /// <summary>Обозреватель файлов телефона.</summary>
    Task ShowFileBrowserAsync();

    /// <summary>
    /// Окно «Новое событие». Возвращает <c>true</c>, если событие было добавлено на телефон.
    /// </summary>
    Task<bool> ShowAddEventAsync(DateTime date);
}

/// <summary>Реализация-заглушка (используется в инструменте скриншотов и тестах).</summary>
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
}
