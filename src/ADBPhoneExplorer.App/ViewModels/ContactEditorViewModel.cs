using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Models;
using System.Globalization;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>The view model of the "Edit contact" window.</summary>
public sealed partial class ContactEditorViewModel : ViewModelBase
{
    private static readonly TypeOption[] PersonalPhoneTypes =
    {
        new(ContactsContract.PhoneType.Mobile, "Мобильный"),
        new(ContactsContract.PhoneType.Home, "Домашний"),
        new(ContactsContract.PhoneType.Other, "Другой"),
        new(ContactsContract.PhoneType.FaxHome, "Факс (дом)")
    };

    private static readonly TypeOption[] WorkPhoneTypes =
    {
        new(ContactsContract.PhoneType.Work, "Рабочий"),
        new(ContactsContract.PhoneType.WorkMobile, "Мобильный (работа)"),
        new(ContactsContract.PhoneType.CompanyMain, "Компания"),
        new(ContactsContract.PhoneType.Fax, "Факс (работа)")
    };

    private static readonly TypeOption[] PersonalEmailTypes =
    {
        new(ContactsContract.EmailType.Home, "Личный"),
        new(ContactsContract.EmailType.Mobile, "Мобильный"),
        new(ContactsContract.EmailType.Other, "Другой")
    };

    private static readonly TypeOption[] WorkEmailTypes =
    {
        new(ContactsContract.EmailType.Work, "Рабочий")
    };

    private static readonly TypeOption[] AddressTypes =
    {
        new(ContactsContract.AddressType.Home, "Домашний"),
        new(ContactsContract.AddressType.Work, "Рабочий"),
        new(ContactsContract.AddressType.Other, "Другой")
    };

    private static readonly TypeOption[] ImTypes =
    {
        new(ContactsContract.ImType.Home, "Домашний"),
        new(ContactsContract.ImType.Work, "Рабочий"),
        new(ContactsContract.ImType.Other, "Другой"),
        new(ContactsContract.ImType.Main, "Основной")
    };

    private static readonly TypeOption[] ImProtocols = ImRowViewModel.DefaultProtocolOptions;

    private readonly AppServices _services;
    private readonly IReadOnlyList<Contact> _siblings;
    private int _index;
    private Contact _base;

    public ContactEditorViewModel(
        AppServices services,
        Contact contact,
        bool isNew,
        IReadOnlyList<Contact>? siblings = null,
        int index = 0)
    {
        _services = services;
        _base = contact.Clone();
        IsNew = isNew;
        _siblings = siblings ?? Array.Empty<Contact>();
        _index = Math.Clamp(index, 0, Math.Max(0, _siblings.Count - 1));

        LoadContact(_base);
    }

    /// <summary>The window asks to be closed: <c>true</c> — if the contact was saved.</summary>
    public event EventHandler<bool>? CloseRequested;

    public ObservableCollection<ContactGroup> Groups { get; } = new();

    public ObservableCollection<ContactAccount> Accounts { get; } = new();

    public ObservableCollection<PhoneRowViewModel> PersonalPhones { get; } = new();

    public ObservableCollection<PhoneRowViewModel> WorkPhones { get; } = new();

    public ObservableCollection<EmailRowViewModel> PersonalEmails { get; } = new();

    public ObservableCollection<EmailRowViewModel> WorkEmails { get; } = new();

    public ObservableCollection<ImRowViewModel> InstantMessages { get; } = new();

    public ObservableCollection<AddressRowViewModel> Addresses { get; } = new();

    public bool HasSiblings => _siblings.Count > 1;

    public string NavigationText => _siblings.Count > 1 ? $"{_index + 1} из {_siblings.Count}" : string.Empty;

    [ObservableProperty]
    private bool _isNew;

    [ObservableProperty]
    private string _firstName = string.Empty;

    [ObservableProperty]
    private string _middleName = string.Empty;

    [ObservableProperty]
    private string _lastName = string.Empty;

    [ObservableProperty]
    private string _prefix = string.Empty;

    [ObservableProperty]
    private string _suffix = string.Empty;

    [ObservableProperty]
    private string _nickname = string.Empty;

    [ObservableProperty]
    private string _birthday = string.Empty;

    /// <summary>The date of birth as a date (for the calendar and keyboard input).</summary>
    [ObservableProperty]
    private DateTime? _birthdayDate;

    /// <summary>true — only the day and month are known (in Android this is "--MM-dd").</summary>
    [ObservableProperty]
    private bool _birthdayWithoutYear;

    /// <summary>The day and month without a year in the "MM-dd" format.</summary>
    [ObservableProperty]
    private string _birthdayMonthDay = string.Empty;

    [ObservableProperty]
    private string _note = string.Empty;

    [ObservableProperty]
    private string _organization = string.Empty;

    [ObservableProperty]
    private string _jobTitle = string.Empty;

    [ObservableProperty]
    private string _department = string.Empty;

    [ObservableProperty]
    private string _website = string.Empty;

    [ObservableProperty]
    private bool _starred;

    [ObservableProperty]
    private ContactGroup? _selectedGroup;

    [ObservableProperty]
    private ContactAccount? _selectedAccount;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _displayNamePreview = string.Empty;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private string _accountText = string.Empty;

    /// <summary>Whether to show the "Account" block (for a new contact — yes).</summary>
    public bool CanChooseAccount => IsNew;

    public IReadOnlyList<TypeOption> PersonalPhoneTypeOptions => PersonalPhoneTypes;

    public IReadOnlyList<TypeOption> WorkPhoneTypeOptions => WorkPhoneTypes;

    public IReadOnlyList<TypeOption> PersonalEmailTypeOptions => PersonalEmailTypes;

    public IReadOnlyList<TypeOption> WorkEmailTypeOptions => WorkEmailTypes;

    public IReadOnlyList<TypeOption> AddressTypeOptions => AddressTypes;

    public IReadOnlyList<TypeOption> ImTypeOptions => ImTypes;

    public IReadOnlyList<TypeOption> ImProtocolOptions => ImProtocols;

    /// <summary>The contact list for the drop-down account selection.</summary>
    public void SetAccounts(IEnumerable<ContactAccount> accounts)
    {
        Accounts.Clear();
        foreach (var account in accounts.Distinct())
        {
            Accounts.Add(account);
        }

        if (Accounts.Count == 0)
        {
            Accounts.Add(new ContactAccount(null, null));
        }

        SelectedAccount = Accounts.FirstOrDefault(a =>
                            string.Equals(a.Type, _base.AccountType, StringComparison.Ordinal) &&
                            string.Equals(a.Name, _base.AccountName, StringComparison.Ordinal))
                        ?? Accounts[0];
    }

    /// <summary>The list of contact groups.</summary>
    public void SetGroups(IEnumerable<ContactGroup> groups)
    {
        Groups.Clear();
        Groups.Add(new ContactGroup { Id = 0, Title = Loc.T("(без группы)") });
        foreach (var group in groups)
        {
            Groups.Add(group);
        }

        var currentGroupId = _base.GroupIds.FirstOrDefault();
        SelectedGroup = Groups.FirstOrDefault(g => g.Id == currentGroupId) ?? Groups[0];
    }

    // --------------------------------------------------------------- loading --

    private void LoadContact(Contact contact)
    {
        _base = contact.Clone();

        FirstName = contact.FirstName ?? string.Empty;
        MiddleName = contact.MiddleName ?? string.Empty;
        LastName = contact.LastName ?? string.Empty;
        Prefix = contact.Prefix ?? string.Empty;
        Suffix = contact.Suffix ?? string.Empty;
        Nickname = contact.Nickname ?? string.Empty;
        Birthday = contact.Birthday ?? string.Empty;
        BirthdayWithoutYear = Birthday.StartsWith("--", StringComparison.Ordinal);
        BirthdayMonthDay = BirthdayWithoutYear ? Birthday[2..] : string.Empty;
        // CalendarDatePicker works with DateTime: a DateTimeOffset property made the binding fail.
        BirthdayDate = DateTime.TryParse(Birthday, CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var parsedBirthday)
            ? parsedBirthday
            : null;
        Note = contact.Note ?? string.Empty;
        Organization = contact.Organization ?? string.Empty;
        JobTitle = contact.JobTitle ?? string.Empty;
        Department = contact.Department ?? string.Empty;
        Website = contact.Website ?? string.Empty;
        Starred = contact.Starred;
        AccountText = contact.AccountDisplay;
        IsNew = contact.RawContactId <= 0;

        PersonalPhones.Clear();
        WorkPhones.Clear();
        PersonalEmails.Clear();
        WorkEmails.Clear();
        InstantMessages.Clear();
        Addresses.Clear();

        foreach (var phone in contact.Phones)
        {
            var isWork = phone.Type is ContactsContract.PhoneType.Work
                or ContactsContract.PhoneType.WorkMobile
                or ContactsContract.PhoneType.CompanyMain
                or ContactsContract.PhoneType.Fax
                or ContactsContract.PhoneType.WorkPager
                or ContactsContract.PhoneType.OtherFax;

            if (isWork)
            {
                WorkPhones.Add(PhoneRowViewModel.FromEntry(phone, WorkPhoneTypes, RemoveRow));
            }
            else
            {
                PersonalPhones.Add(PhoneRowViewModel.FromEntry(phone, PersonalPhoneTypes, RemoveRow));
            }
        }

        foreach (var email in contact.Emails)
        {
            if (email.Type == ContactsContract.EmailType.Work)
            {
                WorkEmails.Add(EmailRowViewModel.FromEntry(email, WorkEmailTypes, RemoveRow));
            }
            else
            {
                PersonalEmails.Add(EmailRowViewModel.FromEntry(email, PersonalEmailTypes, RemoveRow));
            }
        }

        foreach (var im in contact.Ims)
        {
            InstantMessages.Add(ImRowViewModel.FromEntry(im, ImTypes, ImProtocols, RemoveRow));
        }

        foreach (var address in contact.Addresses)
        {
            Addresses.Add(AddressRowViewModel.FromEntry(address, AddressTypes, RemoveRow));
        }

        // In the editor always show one blank row per section,
        // so that the fields are visible right away, not only after "+ Add …".
        if (PersonalPhones.Count == 0)
        {
            PersonalPhones.Add(new PhoneRowViewModel(PersonalPhoneTypes, PersonalPhoneTypes[0], RemoveRow));
        }

        if (PersonalEmails.Count == 0)
        {
            PersonalEmails.Add(new EmailRowViewModel(PersonalEmailTypes, PersonalEmailTypes[0], RemoveRow));
        }

        if (Addresses.Count == 0)
        {
            Addresses.Add(new AddressRowViewModel(AddressTypes, AddressTypes[0], RemoveRow));
        }

        if (InstantMessages.Count == 0)
        {
            InstantMessages.Add(new ImRowViewModel(ImTypes, ImProtocols, ImTypes[2], ImProtocols[0], RemoveRow));
        }

        UpdateTitle();
        ErrorMessage = string.Empty;
        OnPropertyChanged(nameof(CanChooseAccount));
        OnPropertyChanged(nameof(NavigationText));
        OnPropertyChanged(nameof(HasSiblings));
    }

    private void UpdateTitle()
    {
        var name = ComposeDisplayName();
        Title = IsNew
            ? Loc.T("Новый контакт")
            : string.IsNullOrWhiteSpace(name) ? Loc.T("Контакт без имени") : name;
        DisplayNamePreview = string.IsNullOrWhiteSpace(name) ? Loc.T("(имя не задано)") : name;
    }

    private string ComposeDisplayName()
    {
        var parts = new[] { FirstName, MiddleName, LastName }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim());

        var composed = string.Join(' ', parts);
        if (composed.Length > 0)
        {
            return composed;
        }

        return Organization?.Trim() ?? string.Empty;
    }

    partial void OnBirthdayDateChanged(DateTime? value)
    {
        if (BirthdayWithoutYear || value is null)
        {
            return;
        }

        Birthday = value.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    partial void OnBirthdayWithoutYearChanged(bool value)
    {
        if (value)
        {
            BirthdayDate = null;

            if (BirthdayMonthDay.Length == 0 && Birthday.StartsWith("--", StringComparison.Ordinal))
            {
                BirthdayMonthDay = Birthday[2..];
            }

            return;
        }

        // Go back to a regular date.
        if (Birthday.StartsWith("--", StringComparison.Ordinal))
        {
            Birthday = string.Empty;
        }
    }

    partial void OnBirthdayMonthDayChanged(string value)
    {
        if (BirthdayWithoutYear)
        {
            Birthday = "--" + value;
        }
    }

    partial void OnFirstNameChanged(string value) => UpdateTitle();

    partial void OnMiddleNameChanged(string value) => UpdateTitle();

    partial void OnLastNameChanged(string value) => UpdateTitle();

    partial void OnOrganizationChanged(string value) => UpdateTitle();

    // -------------------------------------------------------------- commands --

    private void RemoveRow(EntryRowViewModel row)
    {
        switch (row)
        {
            case PhoneRowViewModel phone:
                PersonalPhones.Remove(phone);
                WorkPhones.Remove(phone);
                break;
            case EmailRowViewModel email:
                PersonalEmails.Remove(email);
                WorkEmails.Remove(email);
                break;
            case ImRowViewModel im:
                InstantMessages.Remove(im);
                break;
            case AddressRowViewModel address:
                Addresses.Remove(address);
                break;
        }
    }

    [RelayCommand]
    private void AddPersonalPhone() =>
        PersonalPhones.Add(new PhoneRowViewModel(PersonalPhoneTypes, PersonalPhoneTypes[0], RemoveRow));

    [RelayCommand]
    private void AddWorkPhone() =>
        WorkPhones.Add(new PhoneRowViewModel(WorkPhoneTypes, WorkPhoneTypes[0], RemoveRow));

    [RelayCommand]
    private void AddPersonalEmail() =>
        PersonalEmails.Add(new EmailRowViewModel(PersonalEmailTypes, PersonalEmailTypes[0], RemoveRow));

    [RelayCommand]
    private void AddWorkEmail() =>
        WorkEmails.Add(new EmailRowViewModel(WorkEmailTypes, WorkEmailTypes[0], RemoveRow));

    [RelayCommand]
    private void AddInstantMessage() =>
        InstantMessages.Add(new ImRowViewModel(ImTypes, ImProtocols, ImTypes[2], ImProtocols[0], RemoveRow));

    [RelayCommand]
    private void AddAddress() =>
        Addresses.Add(new AddressRowViewModel(AddressTypes, AddressTypes[0], RemoveRow));

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving)
        {
            return;
        }

        var contact = BuildContact();

        if (string.IsNullOrWhiteSpace(contact.EffectiveDisplayName) && contact.Phones.Count == 0 &&
            contact.Emails.Count == 0)
        {
            ErrorMessage = Loc.T("Укажите имя, телефон или e-mail — иначе Android не покажет контакт.");
            return;
        }

        var service = _services.Session.Contacts;
        if (service is null)
        {
            ErrorMessage = Loc.T("Нет соединения с телефоном.");
            return;
        }

        IsSaving = true;
        ErrorMessage = string.Empty;

        try
        {
            if (contact.RawContactId <= 0)
            {
                var newId = await service.CreateContactAsync(contact, SelectedAccount).ConfigureAwait(true);
                contact.RawContactId = newId;
                IsNew = false;
                Title = contact.EffectiveDisplayName;
            }
            else
            {
                await service.UpdateContactAsync(contact, _base).ConfigureAwait(true);
            }

            CloseRequested?.Invoke(this, true);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(this, false);

    [RelayCommand]
    private void GoNext() => Navigate(1);

    [RelayCommand]
    private void GoPrevious() => Navigate(-1);

    private void Navigate(int delta)
    {
        if (_siblings.Count < 2)
        {
            return;
        }

        _index = (_index + delta + _siblings.Count) % _siblings.Count;
        var target = _siblings[_index].Clone();
        LoadContact(target);
    }

    /// <summary>Builds the contact from the editor fields.</summary>
    private Contact BuildContact()
    {
        var contact = _base.Clone();
        contact.FirstName = NullIfEmpty(FirstName);
        contact.MiddleName = NullIfEmpty(MiddleName);
        contact.LastName = NullIfEmpty(LastName);
        contact.Prefix = NullIfEmpty(Prefix);
        contact.Suffix = NullIfEmpty(Suffix);
        contact.Nickname = NullIfEmpty(Nickname);
        contact.Birthday = BirthdayWithoutYear
            ? (BirthdayMonthDay.Length > 0 ? "--" + BirthdayMonthDay.Trim() : null)
            : NullIfEmpty(Birthday);
        contact.Note = NullIfEmpty(Note);
        contact.Organization = NullIfEmpty(Organization);
        contact.JobTitle = NullIfEmpty(JobTitle);
        contact.Department = NullIfEmpty(Department);
        contact.Website = NullIfEmpty(Website);
        contact.Starred = Starred;

        var display = ComposeDisplayName();
        contact.DisplayName = display.Length > 0 ? display : null;

        contact.Phones.Clear();
        contact.Phones.AddRange(PersonalPhones
            .Select(row => row.ToEntry())
            .Where(entry => !entry.IsEmpty));
        contact.Phones.AddRange(WorkPhones
            .Select(row => row.ToEntry())
            .Where(entry => !entry.IsEmpty));

        contact.Emails.Clear();
        contact.Emails.AddRange(PersonalEmails
            .Select(row => row.ToEntry())
            .Where(entry => !entry.IsEmpty));
        contact.Emails.AddRange(WorkEmails
            .Select(row => row.ToEntry())
            .Where(entry => !entry.IsEmpty));

        contact.Ims.Clear();
        contact.Ims.AddRange(InstantMessages
            .Select(row => row.ToEntry())
            .Where(entry => !entry.IsEmpty));

        contact.Addresses.Clear();
        contact.Addresses.AddRange(Addresses
            .Select(row => row.ToEntry())
            .Where(entry => !entry.IsEmpty));

        if (IsNew || contact.RawContactId <= 0)
        {
            if (SelectedAccount is not null)
            {
                contact.AccountName = SelectedAccount.Name;
                contact.AccountType = SelectedAccount.Type;
            }
        }

        contact.GroupIds.Clear();
        if (SelectedGroup is { Id: > 0 })
        {
            contact.GroupIds.Add(SelectedGroup.Id);
        }

        return contact;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
