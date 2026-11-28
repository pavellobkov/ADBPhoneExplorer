using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Services;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>Card row: the type caption and the value.</summary>
public sealed record DetailRow(string Kind, string Value);

/// <summary>The view model of the contact card (opened by clicking an entry in the list).</summary>
public sealed partial class ContactCardViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public ContactCardViewModel(AppServices services, Contact contact)
    {
        _services = services;
        Contact = contact.Clone();

        Phones = new ObservableCollection<DetailRow>(Contact.Phones.Select(phone => new DetailRow(
            Core.Android.ContactsContract.PhoneType.DisplayName(phone.Type), phone.Number)));

        Emails = new ObservableCollection<DetailRow>(Contact.Emails.Select(email => new DetailRow(
            Core.Android.ContactsContract.EmailType.DisplayName(email.Type), email.Address)));

        Addresses = new ObservableCollection<DetailRow>(Contact.Addresses.Select(address => new DetailRow(
            Core.Android.ContactsContract.AddressType.DisplayName(address.Type),
            string.Join(", ", new[]
            {
                address.Street, address.City, address.Region, address.PostCode, address.Country
            }.Where(part => !string.IsNullOrWhiteSpace(part))))));

        Ims = new ObservableCollection<DetailRow>(Contact.Ims.Select(im => new DetailRow(
            Core.Android.ContactsContract.ImProtocol.DisplayName(im.Protocol), im.Handle)));

        _ = LoadPhotoAsync();
    }

    /// <summary>The card asks to be closed and reports what to do next.</summary>
    public event EventHandler<ContactCardAction>? ActionRequested;

    /// <summary>The text for the clipboard (copying is done by the window).</summary>
    public event EventHandler<string>? CopyRequested;

    /// <summary>Copy only the full name.</summary>
    [RelayCommand]
    private void CopyName() => CopyRequested?.Invoke(this, Core.ImportExport.ContactTextFormatter.Name(Contact));

    /// <summary>Copy all contact data (the fields are separated by two line breaks).</summary>
    [RelayCommand]
    private void CopyAllData() =>
        CopyRequested?.Invoke(this, Core.ImportExport.ContactTextFormatter.AllData(Contact));

    public Contact Contact { get; }

    public ObservableCollection<DetailRow> Phones { get; }

    public ObservableCollection<DetailRow> Emails { get; }

    public ObservableCollection<DetailRow> Addresses { get; }

    public ObservableCollection<DetailRow> Ims { get; }

    public string DisplayName => Contact.EffectiveDisplayName;

    public string Initials
    {
        get
        {
            var parts = Contact.EffectiveDisplayName
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Take(2)
                .Select(part => char.ToUpperInvariant(part[0]));

            var initials = new string(parts.ToArray());
            return initials.Length == 0 ? "?" : initials;
        }
    }

    public string OrganizationLine
    {
        get
        {
            var parts = new[] { Contact.Organization, Contact.JobTitle }
                .Where(part => !string.IsNullOrWhiteSpace(part))
                .ToArray();
            return string.Join(" · ", parts);
        }
    }

    public string AccountLine => Contact.AccountDisplay;

    public string? Note => Contact.Note;

    public string? Birthday => Contact.Birthday;

    public string? Website => Contact.Website;

    public bool HasOrganization => OrganizationLine.Length > 0;

    public bool HasNote => !string.IsNullOrWhiteSpace(Contact.Note);

    public bool HasBirthday => !string.IsNullOrWhiteSpace(Contact.Birthday);

    public bool HasWebsite => !string.IsNullOrWhiteSpace(Contact.Website);

    public bool HasPhones => Phones.Count > 0;

    public bool HasEmails => Emails.Count > 0;

    public bool HasAddresses => Addresses.Count > 0;

    public bool HasIms => Ims.Count > 0;

    public bool HasPhoto => _photo is not null;

    public bool IsStarred => Contact.Starred;

    public string PrimaryPhone => Contact.PrimaryMobile;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = string.Empty;

    /// <summary>A message about the photo: why it is not shown (for example, the firmware blocks the BLOB).</summary>
    [ObservableProperty]
    private string _photoStatus = string.Empty;

    private Bitmap? _photo;

    /// <summary>The contact photo (if it was downloaded from the phone).</summary>
    public Bitmap? Photo
    {
        get => _photo;
        private set
        {
            if (SetProperty(ref _photo, value))
            {
                OnPropertyChanged(nameof(HasPhoto));
            }
        }
    }

    /// <summary>Loads the photo: the local cache first, then a download from the phone.</summary>
    private async Task LoadPhotoAsync()
    {
        var photos = _services.Session.Photos;
        if (photos is null || Contact.RawContactId <= 0)
        {
            return;
        }

        try
        {
            var cached = photos.TryLoadCachedPhoto(Contact.RawContactId);
            if (cached is not null)
            {
                using var cachedStream = new MemoryStream(cached);
                Photo = new Bitmap(cachedStream);
                return;
            }

            var path = Path.Combine(Path.GetTempPath(), $"mpe-photo-{Contact.RawContactId}.png");
            var downloaded = await photos.DownloadPhotoAsync(Contact.RawContactId, path).ConfigureAwait(true);

            if (downloaded is not null && File.Exists(downloaded))
            {
                Photo = new Bitmap(downloaded);
                return;
            }

            if (await photos.HasPhotoAsync(Contact.RawContactId).ConfigureAwait(true))
            {
                PhotoStatus = Loc.T("Фото есть, но прошивка не отдаёт его через ADB (так ведут себя Samsung). Можно задать фото из файла — оно отправится на телефон через vCard.");
            }
        }
        catch (Exception)
        {
            // A missing photo is not an error: the card will simply show the initials.
        }
    }

    /// <summary>The edit form inside the card (created by the "Edit" button).</summary>
    [ObservableProperty]
    private ContactEditorViewModel? _editor;

    [ObservableProperty]
    private bool _isEditing;

    /// <summary>Opens editing right in the card — fields can be changed and added.</summary>
    [RelayCommand]
    private async Task EditAsync()
    {
        var contacts = _services.Session.Contacts;
        if (contacts is null)
        {
            await _services.Dialogs.ShowMessageAsync(Loc.T("Редактирование"),
                Loc.T("Нет соединения с телефоном.")).ConfigureAwait(true);
            return;
        }

        var editor = new ContactEditorViewModel(_services, Contact.Clone(), isNew: false);

        try
        {
            editor.SetGroups(await contacts.GetGroupsAsync().ConfigureAwait(true));
            editor.SetAccounts(new[]
            {
                await contacts.ResolveDefaultAccountAsync().ConfigureAwait(true),
                new ContactAccount(null, null)
            });
        }
        catch (Exception)
        {
            editor.SetGroups(Array.Empty<ContactGroup>());
            editor.SetAccounts(new[] { new ContactAccount(null, null) });
        }

        editor.CloseRequested += (_, saved) =>
        {
            if (saved)
            {
                // Saved — ask the list to refresh and close the card.
                ActionRequested?.Invoke(this, ContactCardAction.Changed);
                return;
            }

            IsEditing = false;
            Editor = null;
        };

        Editor = editor;
        IsEditing = true;
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditing = false;
        Editor = null;
    }

    [RelayCommand]
    private void Close() => ActionRequested?.Invoke(this, ContactCardAction.None);

    /// <summary>
    /// Asks to open the SMS window. The caller opens the window itself —
    /// otherwise there would be a nested modal dialog, which Avalonia does not display.
    /// </summary>
    [RelayCommand]
    private async Task SendSmsAsync()
    {
        if (string.IsNullOrWhiteSpace(Contact.PrimaryMobile))
        {
            await _services.Dialogs.ShowMessageAsync(Loc.T("Написать SMS"),
                Loc.T("У контакта нет номера телефона.")).ConfigureAwait(true);
            return;
        }

        ActionRequested?.Invoke(this, ContactCardAction.SendSms);
    }

    /// <summary>Saves the contact photo to disk (the "Export photo" equivalent).</summary>
    [RelayCommand]
    private async Task SavePhotoAsync()
    {
        var photos = _services.Session.Photos;
        if (photos is null)
        {
            return;
        }

        var path = await _services.Dialogs
            .PickSaveFileAsync(Loc.T("Сохранить фото контакта"), $"{SafeFileName(DisplayName)}.png", "PNG", "png")
            .ConfigureAwait(true);

        if (path is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var saved = await photos.DownloadPhotoAsync(Contact.RawContactId, path).ConfigureAwait(true);
            StatusText = saved is null ? Loc.T("У контакта нет фото.") : Loc.T("Фото сохранено: {0}", path);
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Ошибка чтения: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Writes the contact photo via a vCard import on the phone.</summary>
    [RelayCommand]
    private async Task ImportPhotoAsync()
    {
        var photos = _services.Session.Photos;
        if (photos is null)
        {
            return;
        }

        var path = await _services.Dialogs
            .PickOpenFileAsync(Loc.T("Выберите изображение"), Loc.T("Изображения"), new[] { "png", "jpg", "jpeg", "webp" })
            .ConfigureAwait(true);

        if (path is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var response = await photos.ImportPhotoAsync(Contact, path).ConfigureAwait(true);
            StatusText = Loc.T("vCard с фото отправлен на телефон. Подтвердите импорт в приложении контактов.");
            await _services.Dialogs.ShowMessageAsync(Loc.T("Фото контакта"),
                Loc.T("Телефону отправлен vCard со снимком. Подтвердите импорт в системном приложении контактов — Android сохранит фото в data15.\n\nОтвет телефона: {0}",
                    response)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Ошибка чтения: {0}", ex.Message);
            await _services.Dialogs.ShowErrorAsync(Loc.T("Не удалось записать фото"), ex.Message).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "contact" : cleaned;
    }
}

/// <summary>The view model of the "Write SMS" window.</summary>
public sealed partial class SmsComposeViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public SmsComposeViewModel(AppServices services, string contactName, string number, string? initialText = null)
    {
        _services = services;
        ContactName = contactName;
        Number = number;
        Text = initialText ?? string.Empty;
    }

    public event EventHandler? CloseRequested;

    public string ContactName { get; }

    [ObservableProperty]
    private string _number;

    [ObservableProperty]
    private string _text;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = string.Empty;

    /// <summary>
    /// Send immediately, without manually pressing "Send" on the phone:
    /// the application opens the message window, finds the button and presses it.
    /// </summary>
    [ObservableProperty]
    private bool _sendImmediately = true;

    [RelayCommand]
    private async Task SendAsync()
    {
        var messages = _services.Session.Messages;
        var sender = _services.Session.SmsSender;

        if (messages is null || sender is null)
        {
            StatusText = Loc.T("Нет соединения с телефоном.");
            return;
        }

        if (string.IsNullOrWhiteSpace(Number))
        {
            StatusText = Loc.T("Укажите номер телефона.");
            return;
        }

        if (string.IsNullOrWhiteSpace(Text) && SendImmediately)
        {
            StatusText = Loc.T("Введите текст сообщения.");
            return;
        }

        IsBusy = true;
        try
        {
            if (!SendImmediately)
            {
                // Simple path: open the message window with the text — the user sends it.
                await messages.ComposeSmsAsync(Number.Trim(), Text).ConfigureAwait(true);
                StatusText = Loc.T("Окно сообщения открыто на телефоне.");
                await _services.Dialogs.ShowMessageAsync(Loc.T("Написать SMS"),
                    Loc.T("На телефоне открыто приложение сообщений с заполненным номером и текстом. Осталось нажать «Отправить».")).ConfigureAwait(true);
                CloseRequested?.Invoke(this, EventArgs.Empty);
                return;
            }

            StatusText = Loc.T("Отправка сообщения…");
            var result = await sender.SendAsync(Number.Trim(), Text ?? string.Empty).ConfigureAwait(true);

            if (result.Sent)
            {
                StatusText = Loc.T("Сообщение отправлено.");
                await _services.Dialogs.ShowMessageAsync(Loc.T("Написать SMS"),
                    Loc.T("Сообщение отправлено: {0}", Number.Trim())).ConfigureAwait(true);
                CloseRequested?.Invoke(this, EventArgs.Empty);
                return;
            }

            StatusText = result.Error ?? Loc.T("Не удалось отправить сообщение.");
            await _services.Dialogs.ShowErrorAsync(Loc.T("Написать SMS"), StatusText).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Ошибка: {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(this, EventArgs.Empty);
}
