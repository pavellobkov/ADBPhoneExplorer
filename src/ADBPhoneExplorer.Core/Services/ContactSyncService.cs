using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>Направление синхронизации.</summary>
public enum SyncDirection
{
    /// <summary>Телефон → файл (backup-направление).</summary>
    PhoneToLocal,

    /// <summary>Файл → телефон.</summary>
    LocalToPhone
}

/// <summary>Одно действие плана синхронизации.</summary>
public sealed class SyncAction
{
    public required string Kind { get; init; }

    public required Contact Subject { get; init; }

    public override string ToString() => $"{Kind}: {Subject.EffectiveDisplayName}";
}

/// <summary>План синхронизации контактов между телефоном и локальным файлом (vCard/CSV).</summary>
public sealed class SyncPlan
{
    public List<Contact> ToAddToPhone { get; } = new();

    public List<(Contact Local, Contact Phone)> ToUpdatePhone { get; } = new();

    public List<Contact> ToAddToLocal { get; } = new();

    public List<Contact> ToDeleteOnPhone { get; } = new();

    public int TotalActions =>
        ToAddToPhone.Count + ToUpdatePhone.Count + ToAddToLocal.Count + ToDeleteOnPhone.Count;

    public string Describe() =>
        $"Добавить на телефон: {ToAddToPhone.Count}, обновить на телефоне: {ToUpdatePhone.Count}, " +
        $"добавить в файл: {ToAddToLocal.Count}, удалить на телефоне: {ToDeleteOnPhone.Count}";
}

/// <summary>
/// Сравнение списков контактов и применение изменений («Multi-sync» из MyPhoneExplorer).
/// </summary>
public sealed class ContactSyncService
{
    /// <summary>Строит план: сравнение локального файла со списком телефона.</summary>
    public SyncPlan BuildPlan(
        IReadOnlyList<Contact> local,
        IReadOnlyList<Contact> phone,
        bool deleteMissingOnPhone = false)
    {
        var plan = new SyncPlan();
        var phoneIndex = phone.ToLookup(PrimaryKey);
        var localIndex = local.ToLookup(PrimaryKey);

        foreach (var localContact in local)
        {
            var key = PrimaryKey(localContact);
            var match = phoneIndex[key].FirstOrDefault();
            if (match is null)
            {
                plan.ToAddToPhone.Add(localContact);
            }
            else if (HasChanges(localContact, match))
            {
                plan.ToUpdatePhone.Add((localContact, match));
            }
        }

        foreach (var phoneContact in phone)
        {
            var key = PrimaryKey(phoneContact);
            if (!localIndex.Contains(key))
            {
                plan.ToAddToLocal.Add(phoneContact);
                if (deleteMissingOnPhone)
                {
                    plan.ToDeleteOnPhone.Add(phoneContact);
                }
            }
        }

        return plan;
    }

    /// <summary>Применяет план к телефону через <see cref="ContactsService"/>.</summary>
    public async Task<SyncPlan> ApplyPlanAsync(
        SyncPlan plan,
        ContactsService contactsService,
        SyncDirection direction,
        IProgress<ProgressReport>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var total = Math.Max(1, plan.TotalActions);
        var done = 0;

        if (direction == SyncDirection.LocalToPhone)
        {
            foreach (var contact in plan.ToAddToPhone)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await contactsService.CreateContactAsync(contact, null, null, cancellationToken).ConfigureAwait(false);
                progress?.Report(new ProgressReport(
                    Loc.T("Создан контакт: {0}", contact.EffectiveDisplayName), 100.0 * ++done / total));
            }

            foreach (var (localContact, phoneContact) in plan.ToUpdatePhone)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var merged = MergeIntoPhone(localContact, phoneContact);
                await contactsService.UpdateContactAsync(merged, phoneContact, null, cancellationToken).ConfigureAwait(false);
                progress?.Report(new ProgressReport(
                    Loc.T("Обновлён контакт: {0}", merged.EffectiveDisplayName), 100.0 * ++done / total));
            }

            foreach (var contact in plan.ToDeleteOnPhone)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await contactsService.DeleteContactAsync(contact.RawContactId, cancellationToken).ConfigureAwait(false);
                progress?.Report(new ProgressReport(
                    Loc.T("Удалён контакт: {0}", contact.EffectiveDisplayName), 100.0 * ++done / total));
            }
        }

        return plan;
    }

    /// <summary>Ключ сопоставления: имя + первый телефон/e-mail (без учёта регистра и форматирования).</summary>
    public static string PrimaryKey(Contact contact)
    {
        var name = Normalize(contact.EffectiveDisplayName);
        var phone = new string(contact.PrimaryMobile.Where(char.IsDigit).ToArray());
        if (phone.Length > 10)
        {
            phone = phone[^10..];
        }

        var email = contact.PrimaryEmail.Trim().ToLowerInvariant();
        return name.Length > 0 ? $"{name}|{phone}" : $"{email}|{phone}";
    }

    /// <summary>Переносит изменённые поля локального контакта в телефонный (с сохранением dataId).</summary>
    public static Contact MergeIntoPhone(Contact localContact, Contact phoneContact)
    {
        var target = phoneContact.Clone();

        target.FirstName = localContact.FirstName ?? target.FirstName;
        target.LastName = localContact.LastName ?? target.LastName;
        target.DisplayName = localContact.DisplayName ?? target.DisplayName;
        target.Note = localContact.Note ?? target.Note;
        target.Organization = localContact.Organization ?? target.Organization;
        target.JobTitle = localContact.JobTitle ?? target.JobTitle;
        target.Website = localContact.Website ?? target.Website;
        target.Birthday = localContact.Birthday ?? target.Birthday;
        target.Nickname = localContact.Nickname ?? target.Nickname;

        if (localContact.Phones.Count > 0)
        {
            target.Phones.Clear();
            foreach (var phone in localContact.Phones)
            {
                var existing = phoneContact.Phones.FirstOrDefault(p =>
                    ContactsService.NormalizePhone(p.Number) == ContactsService.NormalizePhone(phone.Number));
                target.Phones.Add(new Models.PhoneEntry
                {
                    DataId = existing?.DataId ?? 0,
                    Number = phone.Number,
                    Type = phone.Type,
                    Label = phone.Label
                });
            }
        }

        if (localContact.Emails.Count > 0)
        {
            target.Emails.Clear();
            foreach (var email in localContact.Emails)
            {
                var existing = phoneContact.Emails.FirstOrDefault(e =>
                    string.Equals(e.Address, email.Address, StringComparison.OrdinalIgnoreCase));
                target.Emails.Add(new Models.EmailEntry
                {
                    DataId = existing?.DataId ?? 0,
                    Address = email.Address,
                    Type = email.Type,
                    Label = email.Label
                });
            }
        }

        return target;
    }

    private static bool HasChanges(Contact local, Contact phone)
    {
        return Different(local.FirstName, phone.FirstName) ||
               Different(local.LastName, phone.LastName) ||
               Different(local.Note, phone.Note) ||
               Different(local.Organization, phone.Organization) ||
               Different(local.JobTitle, phone.JobTitle) ||
               local.Phones.Count(p => !p.IsEmpty) != phone.Phones.Count(p => !p.IsEmpty) ||
               local.Phones.Where(p => !p.IsEmpty).Any(p =>
                   !phone.Phones.Any(q => ContactsService.NormalizePhone(q.Number) ==
                                          ContactsService.NormalizePhone(p.Number)));
    }

    private static bool Different(string? left, string? right) =>
        !string.Equals(Normalize(left), Normalize(right), StringComparison.Ordinal);

    private static string Normalize(string? value) =>
        (value ?? string.Empty).Trim().ToLowerInvariant();
}
