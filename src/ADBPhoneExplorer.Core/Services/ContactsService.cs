using System.Globalization;
using System.Text;
using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>
/// Чтение и запись контактов через контент-провайдер Android
/// (<c>content://com.android.contacts</c>).
/// Все операции идут через <see cref="IDeviceTransport"/>, то есть фактически через <c>adb shell content ...</c>.
/// </summary>
public sealed class ContactsService : ContentRepository
{
    /// <summary>
    /// Запомненные dataId «одиночных» полей (имя, заметка, организация…), чтобы в рамках одной
    /// сессии не перечитывать таблицу data и не создавать дубликаты строк.
    /// </summary>
    private readonly Dictionary<(long RawContactId, long MimetypeId), long> _knownDataIds = new();

    /// <summary>Наибольший известный _id в raw_contacts (нужен, когда прошивка не печатает URI).</summary>
    private long _maxRawContactId;

    /// <summary>Наибольший известный _id в таблице data.</summary>
    private long _maxDataId;

    /// <summary>Как прошивка хранит имя: как в AOSP или по-своему (Samsung).</summary>
    private NameLayout _nameLayout = NameLayout.Unknown;

    private int _aospNameVotes;
    private int _samsungNameVotes;

    /// <summary>Раскладка строки mimetype=name на конкретной прошивке.</summary>
    private enum NameLayout
    {
        Unknown = 0,

        /// <summary>AOSP: data1 — имя, data2 — фамилия, data3 — отчество, data4 — полное имя.</summary>
        Aosp = 1,

        /// <summary>Samsung: data1 — полное имя, data2 — имя, data3 — фамилия, data4 пустой.</summary>
        Samsung = 2
    }

    public ContactsService(IDeviceTransport transport)
        : base(transport)
    {
    }

    /// <summary>
    /// Читает все контакты: сначала <c>raw_contacts</c>, затем одним запросом все строки <c>data</c>.
    /// </summary>
    /// <param name="progress">Отчёты о прогрессе.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <param name="includeAppContacts">
    /// Включать контакты сторонних приложений (Telegram, WhatsApp, Viber…).
    /// По умолчанию загружается только записная книжка телефона — как в MyPhoneExplorer.
    /// </param>
    public async Task<IReadOnlyList<Contact>> GetContactsAsync(
        IProgress<ProgressReport>? progress = null,
        CancellationToken cancellationToken = default,
        bool includeAppContacts = false)
    {
        progress?.Report(new ProgressReport(Loc.T("Чтение списка контактов (raw_contacts)…"), 5));

        // Пометка deleted=0 отсекает контакты, ожидающие синхронизации удаления.
        // На очень старых прошивках колонки может не быть — тогда повторяем без условия.
        List<ContentRow> rawRows;
        try
        {
            rawRows = await QueryAsync(
                ContactsContract.RawContactsUri,
                ContactsContract.RawContactProjection,
                where: "deleted=0",
                cancellationToken).ConfigureAwait(false);
        }
        catch (DeviceCommandException)
        {
            rawRows = await QueryAsync(
                ContactsContract.RawContactsUri,
                ContactsContract.RawContactProjection,
                where: null,
                cancellationToken).ConfigureAwait(false);
        }

        progress?.Report(new ProgressReport(Loc.T("Строк raw_contacts: {0}", rawRows.Count), 35));

        var dataRows = await QueryAsync(
            ContactsContract.DataUri,
            ContactsContract.DataProjection,
            where: null,
            cancellationToken).ConfigureAwait(false);

        progress?.Report(new ProgressReport(Loc.T("Строк data: {0}", dataRows.Count), 75));

        // Android склеивает несколько raw_contacts в один контакт (contact_id): телефон из
        // записной книжки + профиль Telegram + WhatsApp. Показываем по одной строке на
        // contact_id, иначе в списке будут дубли (у Samsung 3928 записей = 1604 контакта).
        var byContactId = new Dictionary<long, Contact>();
        var rawToGroup = new Dictionary<long, Contact>();
        var orderedRaws = rawRows
            .Where(row => row.GetLong("_id") is not null)
            .Where(row => includeAppContacts ||
                          ContactAccountClassifier.IsPhoneBook(EmptyToNull(row.Get("account_type"))))
            .OrderBy(row => IsLocalAccount(new ContactAccount(
                EmptyToNull(row.Get("account_name")), EmptyToNull(row.Get("account_type")))) ? 0 : 1)
            .ThenBy(row => row.GetLong("_id"));

        foreach (var row in orderedRaws)
        {
            var rawId = row.GetLong("_id")!.Value;
            var contactId = row.GetLong("contact_id") ?? rawId;

            if (!byContactId.TryGetValue(contactId, out var contact))
            {
                contact = new Contact
                {
                    ContactId = contactId,
                    RawContactId = rawId,
                    IsAppContact = ContactAccountClassifier.IsAppAccount(EmptyToNull(row.Get("account_type"))),
                    AccountName = EmptyToNull(row.Get("account_name")),
                    AccountType = EmptyToNull(row.Get("account_type"))
                };

                byContactId[contactId] = contact;
            }

            contact.MergedRawContactIds.Add(rawId);
            contact.Starred |= row.GetBool("starred");

            if (rawId > _maxRawContactId)
            {
                _maxRawContactId = rawId;
            }

            if (string.IsNullOrWhiteSpace(contact.DisplayName) && !string.IsNullOrWhiteSpace(row.Get("display_name")))
            {
                contact.DisplayName = row.Get("display_name");
            }

            rawToGroup[rawId] = contact;
        }

        // Данные основной записи обрабатываем первыми — её имя и поля «главнее».
        foreach (var row in dataRows
                     .Where(row => row.GetLong("raw_contact_id") is not null)
                     .OrderBy(row =>
                     {
                         var rawId = row.GetLong("raw_contact_id")!.Value;
                         return rawToGroup.TryGetValue(rawId, out var group) && group.RawContactId == rawId ? 0 : 1;
                     }))
        {
            var rawId = row.GetLong("raw_contact_id")!.Value;
            if (row.GetLong("_id") is { } dataRowId && dataRowId > _maxDataId)
            {
                _maxDataId = dataRowId;
            }

            if (rawToGroup.TryGetValue(rawId, out var contact))
            {
                ApplyDataRow(contact, row);
            }
        }

        // Один раз определяем раскладку имени, чтобы корректно писать новые контакты.
        if (_samsungNameVotes > _aospNameVotes && _samsungNameVotes >= 3)
        {
            _nameLayout = NameLayout.Samsung;
        }
        else if (_aospNameVotes > 0 && _aospNameVotes >= _samsungNameVotes)
        {
            _nameLayout = NameLayout.Aosp;
        }

        progress?.Report(new ProgressReport(Loc.T("Формирование списка…"), 95));

        var result = byContactId.Values
            .Where(c => c.EffectiveDisplayName.Length > 0 || c.Phones.Count > 0 || c.Emails.Count > 0)
            .OrderBy(c => c.SortName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        if (!includeAppContacts)
        {
            var hidden = byContactId.Count - result.Count;
            progress?.Report(new ProgressReport(
                Loc.T("Контактов телефона: {0} (контакты приложений скрыты: {1})", result.Count, Math.Max(0, hidden)),
                100));
        }
        else
        {
            progress?.Report(new ProgressReport(Loc.T("Контактов загружено: {0}", result.Count), 100));
        }

        return result;
    }

    /// <summary>Перечитывает один контакт (например, после сохранения).</summary>
    public async Task<Contact?> GetContactAsync(long rawContactId, CancellationToken cancellationToken = default)
    {
        var rawRows = await QueryAsync(
            ContactsContract.RawContactsUri,
            ContactsContract.RawContactProjection,
            ContentCommandBuilder.WhereId(rawContactId),
            cancellationToken).ConfigureAwait(false);

        var rawRow = rawRows.FirstOrDefault();
        if (rawRow is null)
        {
            return null;
        }

        var dataRows = await QueryAsync(
            ContactsContract.DataUri,
            ContactsContract.DataProjection,
            ContentCommandBuilder.WhereRawContact(rawContactId),
            cancellationToken).ConfigureAwait(false);

        var contact = new Contact
        {
            RawContactId = rawContactId,
            ContactId = rawRow.GetLong("contact_id"),
            DisplayName = rawRow.Get("display_name"),
            AccountName = EmptyToNull(rawRow.Get("account_name")),
            AccountType = EmptyToNull(rawRow.Get("account_type")),
            Starred = rawRow.GetBool("starred")
        };

        foreach (var row in dataRows)
        {
            ApplyDataRow(contact, row);
        }

        return contact;
    }

    /// <summary>Читает группы контактов.</summary>
    public async Task<IReadOnlyList<ContactGroup>> GetGroupsAsync(CancellationToken cancellationToken = default)
    {
        List<ContentRow> rows;
        try
        {
            rows = await QueryAsync(
                ContactsContract.GroupsUri,
                ContactsContract.GroupProjection,
                where: null,
                cancellationToken).ConfigureAwait(false);
        }
        catch (DeviceCommandException)
        {
            return Array.Empty<ContactGroup>();
        }

        return rows
            .Select(row => new ContactGroup
            {
                Id = row.GetLong("_id") ?? 0,
                Title = row.Get("title") ?? "(без названия)",
                Notes = row.Get("notes"),
                AccountName = EmptyToNull(row.Get("account_name")),
                AccountType = EmptyToNull(row.Get("account_type")),
                Visible = row.GetInt("group_visible") is not 0
            })
            .Where(g => g.Id > 0)
            .OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Определяет учётную запись, в которую можно писать контакты.
    /// На большинстве прошивок это локальный аккаунт телефона, но его имя зависит от вендора,
    /// поэтому аккаунт вычисляется по уже существующим raw_contacts.
    /// </summary>
    public async Task<ContactAccount> ResolveDefaultAccountAsync(
        IProgress<ProgressReport>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report(new ProgressReport(Loc.T("Определение учётной записи контактов…")));

        try
        {
            var rows = await QueryAsync(
                ContactsContract.RawContactsUri,
                new[] { "account_name", "account_type" },
                where: null,
                cancellationToken).ConfigureAwait(false);

            var accounts = rows
                .Select(r => new ContactAccount(EmptyToNull(r.Get("account_name")), EmptyToNull(r.Get("account_type"))))
                .GroupBy(a => (a.Name, a.Type))
                .Select(g => new { Account = g.First(), Count = g.Count() })
                .OrderByDescending(x => ScoreAccount(x.Account, x.Count))
                .ToList();

            if (accounts.Count > 0)
            {
                return accounts[0].Account;
            }
        }
        catch (DeviceCommandException)
        {
            // Провайдер может быть недоступен или пуст — тогда пишем в локальный аккаунт.
        }

        return new ContactAccount(null, null);
    }

    private static int ScoreAccount(ContactAccount account, int count)
    {
        var bonus = 0;
        if (IsLocalAccount(account))
        {
            bonus += 10_000;
        }
        else if (account.Type?.Contains("google", StringComparison.OrdinalIgnoreCase) == true)
        {
            bonus += 500;
        }

        return bonus + Math.Min(count, 500);
    }

    private static bool IsLocalAccount(ContactAccount account)
    {
        var type = account.Type ?? string.Empty;
        return account is { Name: null, Type: null } ||
               type.Equals("LOCAL", StringComparison.OrdinalIgnoreCase) ||
               type.Equals("local", StringComparison.OrdinalIgnoreCase) ||
               type.Equals("vnd.sec.contact.phone", StringComparison.OrdinalIgnoreCase) ||
               type.Equals("com.android.contacts.local", StringComparison.OrdinalIgnoreCase) ||
               type.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Создаёт контакт: строку в <c>raw_contacts</c>, затем строки в <c>data</c> для каждого поля.
    /// </summary>
    public async Task<long> CreateContactAsync(
        Contact contact,
        ContactAccount? targetAccount = null,
        IProgress<ProgressReport>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var account = contact.AccountType is not null || contact.AccountName is not null
            ? new ContactAccount(contact.AccountName, contact.AccountType)
            : targetAccount ?? new ContactAccount(null, null);

        var insertValues = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
        {
            ["starred"] = ContentValue.Int(contact.Starred ? 1 : 0)
        };

        if (!account.IsLocal && !string.IsNullOrEmpty(account.Type))
        {
            if (!string.IsNullOrEmpty(account.Name))
            {
                insertValues["account_name"] = ContentValue.Str(account.Name);
            }

            insertValues["account_type"] = ContentValue.Str(account.Type);
        }

        progress?.Report(new ProgressReport(Loc.T("Создание контакта (raw_contacts)…"), 20));

        var command = ContentCommandBuilder.Insert(ContactsContract.RawContactsUri, insertValues);
        var before = _maxRawContactId;
        var result = await RunAsync(command, cancellationToken).ConfigureAwait(false);
        result.ThrowIfFailed();

        // AOSP печатает URI новой строки, а Samsung (и часть прошивок) — нет.
        // В этом случае ищем появившуюся строку по возрастанию _id.
        var rawContactId = ContentInsertResult.TryParseId(result.Output)
                           ?? await FindInsertedIdAsync(ContactsContract.RawContactsUri, before, cancellationToken)
                               .ConfigureAwait(false);

        if (rawContactId is null or 0)
        {
            throw new DeviceCommandException(command, result.ExitCode,
                Loc.T("Провайдер не вернул _id созданного контакта. Ответ: {0}", result.Output.Trim()));
        }

        _maxRawContactId = Math.Max(_maxRawContactId, rawContactId.Value);

        contact.RawContactId = rawContactId.Value;
        contact.AccountName = account.Name;
        contact.AccountType = account.Type;

        progress?.Report(new ProgressReport(Loc.T("Контакт #{0} создан, запись полей…", rawContactId), 45));

        await WriteAllFieldsAsync(contact, rawContactId.Value, progress, cancellationToken).ConfigureAwait(false);

        progress?.Report(new ProgressReport(Loc.T("Готово"), 100));
        return rawContactId.Value;
    }

    /// <summary>
    /// Обновляет существующий контакт, отправляя на телефон <b>только изменённые</b> поля.
    /// </summary>
    /// <param name="contact">Контакт после редактирования.</param>
    /// <param name="original">
    /// Контакт до редактирования (тот, что был открыт в редакторе). Позволяет сравнить поля и
    /// не гонять десятки команд на каждое сохранение: на медленных прошивках каждая команда
    /// занимает до 1–2 секунд.
    /// </param>
    /// <param name="progress">Отчёты о прогрессе.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    public async Task UpdateContactAsync(
        Contact contact,
        Contact? original = null,
        IProgress<ProgressReport>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (contact.RawContactId <= 0)
        {
            throw new InvalidOperationException(Loc.T("Контакт ещё не сохранён на телефоне — используйте CreateContactAsync()."));
        }

        // Если исходное состояние не передали — читаем контакт с телефона,
        // иначе сравнение «до/после» не сработает и мы ничего не отправим.
        original ??= await GetContactAsync(contact.RawContactId, cancellationToken).ConfigureAwait(false)
                     ?? contact;

        progress?.Report(new ProgressReport(Loc.T("Сохранение полей…", 5), 5));

        // Ошибки по отдельным полям не должны отменять сохранение остальных:
        // например, Samsung не принимает значения с двоеточием.
        var failures = new List<string>();

        // «Избранное» хранится в raw_contacts — отправляем, только если изменилось.
        if (contact.Starred != original.Starred || original.RawContactId != contact.RawContactId)
        {
            var starCommand = ContentCommandBuilder.Update(
                ContactsContract.RawContactsUri,
                new Dictionary<string, ContentValue> { ["starred"] = ContentValue.Int(contact.Starred ? 1 : 0) },
                ContentCommandBuilder.WhereId(contact.RawContactId));

            await TryStepAsync(Loc.T("Избранное"), starCommand, failures, cancellationToken).ConfigureAwait(false);
        }

        var changedFields = 0;

        // ---- Имя ----
        if (!NameEquals(contact, original))
        {
            var display = contact.EffectiveDisplayName;
            var nameValues = new Dictionary<string, ContentValue>(StringComparer.Ordinal);

            if (_nameLayout == NameLayout.Samsung)
            {
                nameValues["data1"] = ContentValue.Str(display);
                nameValues["data2"] = ContentValue.Str(contact.FirstName ?? string.Empty);
                nameValues["data3"] = ContentValue.Str(contact.LastName ?? string.Empty);
            }
            else
            {
                nameValues["data1"] = ContentValue.Str(contact.FirstName ?? string.Empty);
                nameValues["data2"] = ContentValue.Str(contact.LastName ?? string.Empty);
                nameValues["data3"] = ContentValue.Str(contact.MiddleName ?? string.Empty);
                nameValues["data4"] = ContentValue.Str(display);
            }

            nameValues["data5"] = ContentValue.Str(contact.Prefix ?? string.Empty);
            nameValues["data6"] = ContentValue.Str(contact.Suffix ?? string.Empty);

            if (contact.NameDataId > 0)
            {
                var update = ContentCommandBuilder.Update(ContactsContract.DataUri, nameValues,
                    ContentCommandBuilder.WhereId(contact.NameDataId));
                await TryStepAsync(Loc.T("Имя"), update, failures, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                try
                {
                    await UpsertSingleRowAsync(contact.RawContactId, ContactsContract.Mimetype.Name,
                        ContactsContract.MimetypeId.Name, nameValues, 0, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    failures.Add(Loc.T("Имя") + ": " + ex.Message);
                }
            }

            changedFields++;
            progress?.Report(new ProgressReport(Loc.T("Сохранено изменений: {0}", changedFields), 25));
        }

        // ---- Телефоны ----
        changedFields += await SyncPhonesAsync(contact, original, progress, changedFields, failures, cancellationToken)
            .ConfigureAwait(false);

        // ---- E-mail ----
        changedFields += await SyncEmailsAsync(contact, original, progress, changedFields, failures, cancellationToken)
            .ConfigureAwait(false);

        // ---- Адреса ----
        changedFields += await SyncAddressesAsync(contact, original, progress, changedFields, failures, cancellationToken)
            .ConfigureAwait(false);

        // ---- Мессенджеры ----
        changedFields += await SyncImsAsync(contact, original, progress, changedFields, failures, cancellationToken)
            .ConfigureAwait(false);

        // ---- Одиночные поля ----
        changedFields += await SyncSingleValueAsync(contact.RawContactId, ContactsContract.Mimetype.Note,
            ContactsContract.MimetypeId.Note, contact.NoteDataId, contact.Note, original.Note, "data1",
            Loc.T("Заметки"), failures, cancellationToken).ConfigureAwait(false);

        changedFields += await SyncSingleValueAsync(contact.RawContactId, ContactsContract.Mimetype.Nickname,
            ContactsContract.MimetypeId.Nickname, contact.NicknameDataId, contact.Nickname, original.Nickname, "data1",
            Loc.T("Прозвище"), failures, cancellationToken).ConfigureAwait(false);

        changedFields += await SyncSingleValueAsync(contact.RawContactId, ContactsContract.Mimetype.Organization,
            ContactsContract.MimetypeId.Organization, contact.OrganizationDataId, contact.Organization,
            original.Organization, "data1", Loc.T("Организация"), failures, cancellationToken).ConfigureAwait(false);

        changedFields += await SyncSingleValueAsync(contact.RawContactId, ContactsContract.Mimetype.Website,
            ContactsContract.MimetypeId.Website, contact.WebsiteDataId, contact.Website, original.Website, "data1",
            Loc.T("Веб-сайт"), failures, cancellationToken).ConfigureAwait(false);

        changedFields += await SyncSingleValueAsync(contact.RawContactId, ContactsContract.Mimetype.Event,
            ContactsContract.MimetypeId.Event, contact.BirthdayDataId, contact.Birthday, original.Birthday, "data1",
            Loc.T("День рождения"), failures, cancellationToken).ConfigureAwait(false);

        progress?.Report(new ProgressReport(
            changedFields == 0
                ? Loc.T("Изменений нет — данные не отправлялись")
                : Loc.T("Сохранено изменений: {0}", changedFields),
            100));

        // Если что-то не сохранилось — сообщаем об этом, но остальные поля уже записаны.
        if (failures.Count > 0)
        {
            throw new ContactSaveException(
                Loc.T("Не удалось сохранить поля: {0}.\nОстальные данные сохранены — они уже на телефоне.",
                    string.Join("; ", failures)),
                failures);
        }
    }

    /// <summary>Синхронизирует телефонные номера: update/insert/delete только по изменениям.</summary>
    private async Task<int> SyncPhonesAsync(
        Contact contact,
        Contact original,
        IProgress<ProgressReport>? progress,
        int alreadyChanged,
        List<string> failures,
        CancellationToken cancellationToken)
    {
        var originalById = original.Phones.Where(entry => entry.DataId > 0)
            .ToDictionary(entry => entry.DataId);
        var live = contact.Phones.Where(entry => !entry.IsEmpty).ToList();
        var changed = 0;

        foreach (var phone in live)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (phone.DataId > 0 && originalById.TryGetValue(phone.DataId, out var previous) && PhoneEquals(phone, previous))
            {
                continue;
            }

            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["data1"] = ContentValue.Str(phone.Number.Trim()),
                ["data2"] = ContentValue.Int(phone.Type),
                ["data3"] = ContentValue.Str(phone.Label ?? string.Empty),
                ["data4"] = ContentValue.Str(NormalizePhoneOrNull(phone.Number))
            };

            try
            {
                await SaveListRowAsync(contact.RawContactId, ContactsContract.Mimetype.Phone,
                    ContactsContract.MimetypeId.Phone, values, phone.DataId, cancellationToken).ConfigureAwait(false);
                changed++;
            }
            catch (Exception ex)
            {
                failures.Add(Loc.T("Телефон {0}", phone.Number) + ": " + ex.Message);
            }

            progress?.Report(new ProgressReport(Loc.T("Сохранено изменений: {0}", alreadyChanged + changed),
                Math.Min(90, 30 + changed * 10)));
        }

        changed += await DeleteRemovedRowsAsync(
            original.Phones.Where(entry => entry.DataId > 0).Select(entry => entry.DataId),
            live.Where(entry => entry.DataId > 0).Select(entry => entry.DataId),
            cancellationToken).ConfigureAwait(false);

        return changed;
    }

    private async Task<int> SyncEmailsAsync(
        Contact contact,
        Contact original,
        IProgress<ProgressReport>? progress,
        int alreadyChanged,
        List<string> failures,
        CancellationToken cancellationToken)
    {
        var originalById = original.Emails.Where(entry => entry.DataId > 0)
            .ToDictionary(entry => entry.DataId);
        var live = contact.Emails.Where(entry => !entry.IsEmpty).ToList();
        var changed = 0;

        foreach (var email in live)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (email.DataId > 0 && originalById.TryGetValue(email.DataId, out var previous) &&
                string.Equals(email.Address, previous.Address, StringComparison.OrdinalIgnoreCase) &&
                email.Type == previous.Type)
            {
                continue;
            }

            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["data1"] = ContentValue.Str(email.Address.Trim()),
                ["data2"] = ContentValue.Int(email.Type),
                ["data3"] = ContentValue.Str(email.Label ?? string.Empty)
            };

            try
            {
                await SaveListRowAsync(contact.RawContactId, ContactsContract.Mimetype.Email,
                    ContactsContract.MimetypeId.Email, values, email.DataId, cancellationToken).ConfigureAwait(false);
                changed++;
            }
            catch (Exception ex)
            {
                failures.Add(Loc.T("E-mail {0}", email.Address) + ": " + ex.Message);
            }

            progress?.Report(new ProgressReport(Loc.T("Сохранено изменений: {0}", alreadyChanged + changed),
                Math.Min(92, 40 + changed * 10)));
        }

        changed += await DeleteRemovedRowsAsync(
            original.Emails.Where(entry => entry.DataId > 0).Select(entry => entry.DataId),
            live.Where(entry => entry.DataId > 0).Select(entry => entry.DataId),
            cancellationToken).ConfigureAwait(false);

        return changed;
    }

    private async Task<int> SyncAddressesAsync(
        Contact contact,
        Contact original,
        IProgress<ProgressReport>? progress,
        int alreadyChanged,
        List<string> failures,
        CancellationToken cancellationToken)
    {
        var originalById = original.Addresses.Where(entry => entry.DataId > 0)
            .ToDictionary(entry => entry.DataId);
        var live = contact.Addresses.Where(entry => !entry.IsEmpty).ToList();
        var changed = 0;

        foreach (var address in live)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (address.DataId > 0 && originalById.TryGetValue(address.DataId, out var previous) && AddressEquals(address, previous))
            {
                continue;
            }

            var formatted = string.Join(", ", new[]
            {
                address.Street, address.City, address.Region, address.PostCode, address.Country
            }.Where(part => !string.IsNullOrWhiteSpace(part)));

            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["data1"] = ContentValue.Str(formatted),
                ["data2"] = ContentValue.Int(address.Type),
                ["data3"] = ContentValue.Str(address.Label ?? string.Empty),
                ["data4"] = ContentValue.Str(address.Street ?? string.Empty),
                ["data5"] = ContentValue.Str(address.PoBox ?? string.Empty),
                ["data6"] = ContentValue.Str(address.Neighborhood ?? string.Empty),
                ["data7"] = ContentValue.Str(address.City ?? string.Empty),
                ["data8"] = ContentValue.Str(address.Region ?? string.Empty),
                ["data9"] = ContentValue.Str(address.PostCode ?? string.Empty),
                ["data10"] = ContentValue.Str(address.Country ?? string.Empty)
            };

            try
            {
                await SaveListRowAsync(contact.RawContactId, ContactsContract.Mimetype.Postal,
                    ContactsContract.MimetypeId.Postal, values, address.DataId, cancellationToken).ConfigureAwait(false);
                changed++;
            }
            catch (Exception ex)
            {
                failures.Add(Loc.T("Адрес") + ": " + ex.Message);
            }
        }

        changed += await DeleteRemovedRowsAsync(
            original.Addresses.Where(entry => entry.DataId > 0).Select(entry => entry.DataId),
            live.Where(entry => entry.DataId > 0).Select(entry => entry.DataId),
            cancellationToken).ConfigureAwait(false);

        return changed;
    }

    private async Task<int> SyncImsAsync(
        Contact contact,
        Contact original,
        IProgress<ProgressReport>? progress,
        int alreadyChanged,
        List<string> failures,
        CancellationToken cancellationToken)
    {
        var originalById = original.Ims.Where(entry => entry.DataId > 0)
            .ToDictionary(entry => entry.DataId);
        var live = contact.Ims.Where(entry => !entry.IsEmpty).ToList();
        var changed = 0;

        foreach (var im in live)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (im.DataId > 0 && originalById.TryGetValue(im.DataId, out var previous) &&
                string.Equals(im.Handle, previous.Handle, StringComparison.OrdinalIgnoreCase) &&
                im.Type == previous.Type && string.Equals(im.Protocol, previous.Protocol, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["data1"] = ContentValue.Str(im.Handle.Trim()),
                ["data2"] = ContentValue.Int(im.Type),
                ["data5"] = ContentValue.Str(im.Protocol),
                ["data6"] = ContentValue.Str(im.CustomProtocol ?? string.Empty)
            };

            try
            {
                await SaveListRowAsync(contact.RawContactId, ContactsContract.Mimetype.Im,
                    ContactsContract.MimetypeId.Im, values, im.DataId, cancellationToken).ConfigureAwait(false);
                changed++;
            }
            catch (Exception ex)
            {
                failures.Add(Loc.T("Мессенджер {0}", im.Handle) + ": " + ex.Message);
            }
        }

        changed += await DeleteRemovedRowsAsync(
            original.Ims.Where(entry => entry.DataId > 0).Select(entry => entry.DataId),
            live.Where(entry => entry.DataId > 0).Select(entry => entry.DataId),
            cancellationToken).ConfigureAwait(false);

        return changed;
    }

    /// <summary>Удаляет строки, которых больше нет в модели (по известным dataId из «до»).</summary>
    private async Task<int> DeleteRemovedRowsAsync(
        IEnumerable<long> originalIds,
        IEnumerable<long> keptIds,
        CancellationToken cancellationToken)
    {
        var keep = keptIds.ToHashSet();
        var removed = originalIds.Where(id => id > 0 && !keep.Contains(id)).ToList();

        foreach (var id in removed)
        {
            var delete = ContentCommandBuilder.Delete(ContactsContract.DataUri, ContentCommandBuilder.WhereId(id));
            (await RunAsync(delete, cancellationToken).ConfigureAwait(false)).ThrowIfFailed();
        }

        return removed.Count;
    }

    /// <summary>Обновляет одиночное поле, только если значение изменилось.</summary>
    private async Task<int> SyncSingleValueAsync(
        long rawContactId,
        string mimetype,
        long mimetypeId,
        long dataId,
        string? value,
        string? originalValue,
        string column,
        string fieldLabel,
        List<string> failures,
        CancellationToken cancellationToken)
    {
        if (string.Equals((value ?? string.Empty).Trim(), (originalValue ?? string.Empty).Trim(),
                StringComparison.Ordinal) && dataId > 0)
        {
            return 0;
        }

        try
        {
            await SaveSingleValueAsync(rawContactId, mimetype, mimetypeId, dataId, value, cancellationToken)
                .ConfigureAwait(false);
            return 1;
        }
        catch (Exception ex)
        {
            failures.Add(fieldLabel + ": " + ex.Message);
            return 0;
        }
    }

    /// <summary>Выполняет один шаг сохранения, запоминая ошибку вместо её проброса.</summary>
    private async Task TryStepAsync(
        string label,
        string command,
        List<string> failures,
        CancellationToken cancellationToken)
    {
        try
        {
            ThrowIfFailedWithHint(await RunAsync(command, cancellationToken).ConfigureAwait(false), command);
        }
        catch (Exception ex)
        {
            failures.Add(label + ": " + ex.Message);
        }
    }

    private static bool NameEquals(Contact contact, Contact original) =>
        string.Equals(contact.FirstName ?? string.Empty, original.FirstName ?? string.Empty, StringComparison.Ordinal) &&
        string.Equals(contact.LastName ?? string.Empty, original.LastName ?? string.Empty, StringComparison.Ordinal) &&
        string.Equals(contact.MiddleName ?? string.Empty, original.MiddleName ?? string.Empty, StringComparison.Ordinal) &&
        string.Equals(contact.Prefix ?? string.Empty, original.Prefix ?? string.Empty, StringComparison.Ordinal) &&
        string.Equals(contact.Suffix ?? string.Empty, original.Suffix ?? string.Empty, StringComparison.Ordinal) &&
        string.Equals(contact.EffectiveDisplayName, original.EffectiveDisplayName, StringComparison.Ordinal);

    private static bool PhoneEquals(PhoneEntry left, PhoneEntry right) =>
        string.Equals(NormalizePhone(left.Number), NormalizePhone(right.Number), StringComparison.Ordinal) &&
        left.Type == right.Type &&
        string.Equals(left.Label ?? string.Empty, right.Label ?? string.Empty, StringComparison.Ordinal);

    private static bool AddressEquals(PostalEntry left, PostalEntry right) =>
        string.Equals(left.Street ?? string.Empty, right.Street ?? string.Empty, StringComparison.Ordinal) &&
        string.Equals(left.City ?? string.Empty, right.City ?? string.Empty, StringComparison.Ordinal) &&
        string.Equals(left.Region ?? string.Empty, right.Region ?? string.Empty, StringComparison.Ordinal) &&
        string.Equals(left.PostCode ?? string.Empty, right.PostCode ?? string.Empty, StringComparison.Ordinal) &&
        string.Equals(left.Country ?? string.Empty, right.Country ?? string.Empty, StringComparison.Ordinal) &&
        left.Type == right.Type;

    /// <summary>
    /// Удаляет контакт вместе со всеми склеенными raw-записями (как «Удалить» в приложении
    /// контактов Android).
    /// </summary>
    public async Task DeleteContactAsync(Contact contact, CancellationToken cancellationToken = default)
    {
        var ids = contact.MergedRawContactIds.Count > 0
            ? contact.MergedRawContactIds.Distinct().ToList()
            : new List<long> { contact.RawContactId };

        foreach (var rawContactId in ids.Where(id => id > 0))
        {
            await DeleteContactAsync(rawContactId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Удаляет контакт (строку raw_contacts вместе со всеми полями).</summary>
    public async Task DeleteContactAsync(long rawContactId, CancellationToken cancellationToken = default)
    {
        var command = ContentCommandBuilder.Delete(
            ContactsContract.RawContactsUri,
            ContentCommandBuilder.WhereId(rawContactId));

        var result = await RunAsync(command, cancellationToken).ConfigureAwait(false);
        result.ThrowIfFailed();

        var affected = ContentAffectedRows.TryParse(result.Output);
        if (affected is 0)
        {
            throw new DeviceCommandException(command, result.ExitCode,
                Loc.T("Провайдер не удалил ни одной строки. Возможно, контакт принадлежит read-only аккаунту."));
        }
    }

    /// <summary>Добавляет контакт в группу (строка mimetype=group_membership в таблице data).</summary>
    public async Task AddToGroupAsync(long rawContactId, long groupId, CancellationToken cancellationToken = default)
    {
        var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
        {
            ["raw_contact_id"] = ContentValue.Int(rawContactId),
            ["mimetype"] = ContentValue.Str(ContactsContract.Mimetype.GroupMembership),
            ["data1"] = ContentValue.Int(groupId)
        };

        (await RunAsync(ContentCommandBuilder.Insert(ContactsContract.DataUri, values), cancellationToken)
            .ConfigureAwait(false)).ThrowIfFailed();
    }

    private async Task WriteAllFieldsAsync(
        Contact contact,
        long rawContactId,
        IProgress<ProgressReport>? progress,
        CancellationToken cancellationToken)
    {
        // У агрегированного контакта поля могут лежать в разных raw-записях:
        // при удалении полей нужно смотреть все, иначе «удалённый» номер вернётся после обновления.
        var mergedIds = contact.MergedRawContactIds.Count > 0
            ? contact.MergedRawContactIds.Distinct().ToArray()
            : new[] { rawContactId };

        // ---- Имя (одиночная строка) ----
        var display = contact.EffectiveDisplayName;
        if (display.Length > 0 ||
            !string.IsNullOrWhiteSpace(contact.FirstName) ||
            !string.IsNullOrWhiteSpace(contact.LastName))
        {
            var nameValues = new Dictionary<string, ContentValue>(StringComparer.Ordinal);

            if (_nameLayout == NameLayout.Samsung)
            {
                // Samsung: полное имя в data1, имя в data2, фамилия в data3.
                nameValues["data1"] = ContentValue.Str(display);
                nameValues["data2"] = ContentValue.Str(contact.FirstName ?? string.Empty);
                nameValues["data3"] = ContentValue.Str(contact.LastName ?? string.Empty);
            }
            else
            {
                // AOSP: data1 — имя, data2 — фамилия, data3 — отчество, data4 — полное имя.
                nameValues["data1"] = ContentValue.Str(contact.FirstName ?? string.Empty);
                nameValues["data2"] = ContentValue.Str(contact.LastName ?? string.Empty);
                nameValues["data3"] = ContentValue.Str(contact.MiddleName ?? string.Empty);
                nameValues["data4"] = ContentValue.Str(display);
            }

            nameValues["data5"] = ContentValue.Str(contact.Prefix ?? string.Empty);
            nameValues["data6"] = ContentValue.Str(contact.Suffix ?? string.Empty);

            await UpsertSingleRowAsync(rawContactId, ContactsContract.Mimetype.Name,
                ContactsContract.MimetypeId.Name, nameValues, contact.NameDataId, cancellationToken)
                .ConfigureAwait(false);
        }

        // ---- Телефоны ----
        progress?.Report(new ProgressReport(Loc.T("Сохранение телефонов…"), 60));
        var livePhones = contact.Phones.Where(p => !p.IsEmpty).ToList();
        foreach (var phone in livePhones)
        {
            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["data1"] = ContentValue.Str(phone.Number.Trim()),
                ["data2"] = ContentValue.Int(phone.Type),
                ["data3"] = ContentValue.Str(phone.Label ?? string.Empty),
                ["data4"] = ContentValue.Str(NormalizePhoneOrNull(phone.Number))
            };

            var phoneDataId = await SaveListRowAsync(rawContactId, ContactsContract.Mimetype.Phone,
                ContactsContract.MimetypeId.Phone, values, phone.DataId, cancellationToken).ConfigureAwait(false);
            if (phoneDataId > 0)
            {
                phone.DataId = phoneDataId;
            }
        }

        await DeleteRemovedListRowsAsync(rawContactId, ContactsContract.Mimetype.Phone,
            livePhones.Select(p => p.DataId).Where(id => id > 0).ToList(), cancellationToken, mergedIds).ConfigureAwait(false);

        // ---- E-mail ----
        progress?.Report(new ProgressReport(Loc.T("Сохранение e-mail…"), 70));
        var liveEmails = contact.Emails.Where(e => !e.IsEmpty).ToList();
        foreach (var email in liveEmails)
        {
            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["data1"] = ContentValue.Str(email.Address.Trim()),
                ["data2"] = ContentValue.Int(email.Type),
                ["data3"] = ContentValue.Str(email.Label ?? string.Empty)
            };

            var emailDataId = await SaveListRowAsync(rawContactId, ContactsContract.Mimetype.Email,
                ContactsContract.MimetypeId.Email, values, email.DataId, cancellationToken).ConfigureAwait(false);
            if (emailDataId > 0)
            {
                email.DataId = emailDataId;
            }
        }

        await DeleteRemovedListRowsAsync(rawContactId, ContactsContract.Mimetype.Email,
            liveEmails.Select(e => e.DataId).Where(id => id > 0).ToList(), cancellationToken, mergedIds).ConfigureAwait(false);

        // ---- Адреса и мессенджеры ----
        progress?.Report(new ProgressReport(Loc.T("Сохранение адресов…"), 80));
        var liveAddresses = contact.Addresses.Where(a => !a.IsEmpty).ToList();
        foreach (var address in liveAddresses)
        {
            var formatted = string.Join(", ", new[]
            {
                address.Street, address.City, address.Region, address.PostCode, address.Country
            }.Where(s => !string.IsNullOrWhiteSpace(s)));

            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["data1"] = ContentValue.Str(formatted),
                ["data2"] = ContentValue.Int(address.Type),
                ["data3"] = ContentValue.Str(address.Label ?? string.Empty),
                ["data4"] = ContentValue.Str(address.Street ?? string.Empty),
                ["data5"] = ContentValue.Str(address.PoBox ?? string.Empty),
                ["data6"] = ContentValue.Str(address.Neighborhood ?? string.Empty),
                ["data7"] = ContentValue.Str(address.City ?? string.Empty),
                ["data8"] = ContentValue.Str(address.Region ?? string.Empty),
                ["data9"] = ContentValue.Str(address.PostCode ?? string.Empty),
                ["data10"] = ContentValue.Str(address.Country ?? string.Empty)
            };

            var addressDataId = await SaveListRowAsync(rawContactId, ContactsContract.Mimetype.Postal,
                ContactsContract.MimetypeId.Postal, values, address.DataId, cancellationToken).ConfigureAwait(false);
            if (addressDataId > 0)
            {
                address.DataId = addressDataId;
            }
        }

        await DeleteRemovedListRowsAsync(rawContactId, ContactsContract.Mimetype.Postal,
            liveAddresses.Select(a => a.DataId).Where(id => id > 0).ToList(), cancellationToken, mergedIds).ConfigureAwait(false);

        var liveIms = contact.Ims.Where(i => !i.IsEmpty).ToList();
        foreach (var im in liveIms)
        {
            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["data1"] = ContentValue.Str(im.Handle.Trim()),
                ["data2"] = ContentValue.Int(im.Type),
                ["data5"] = ContentValue.Str(im.Protocol),
                ["data6"] = ContentValue.Str(im.CustomProtocol ?? string.Empty)
            };

            var imDataId = await SaveListRowAsync(rawContactId, ContactsContract.Mimetype.Im,
                ContactsContract.MimetypeId.Im, values, im.DataId, cancellationToken).ConfigureAwait(false);
            if (imDataId > 0)
            {
                im.DataId = imDataId;
            }
        }

        await DeleteRemovedListRowsAsync(rawContactId, ContactsContract.Mimetype.Im,
            liveIms.Select(i => i.DataId).Where(id => id > 0).ToList(), cancellationToken, mergedIds).ConfigureAwait(false);

        // ---- Одиночные поля ----
        progress?.Report(new ProgressReport(Loc.T("Сохранение заметок и прочего…"), 88));

        await SaveSingleValueAsync(rawContactId, ContactsContract.Mimetype.Note,
            ContactsContract.MimetypeId.Note, contact.NoteDataId, contact.Note, cancellationToken)
            .ConfigureAwait(false);

        await SaveSingleValueAsync(rawContactId, ContactsContract.Mimetype.Nickname,
            ContactsContract.MimetypeId.Nickname, contact.NicknameDataId, contact.Nickname, cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(contact.Organization) || !string.IsNullOrWhiteSpace(contact.JobTitle))
        {
            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["data1"] = ContentValue.Str(contact.Organization ?? string.Empty),
                ["data4"] = ContentValue.Str(contact.JobTitle ?? string.Empty),
                ["data5"] = ContentValue.Str(contact.Department ?? string.Empty)
            };

            await UpsertSingleRowAsync(rawContactId, ContactsContract.Mimetype.Organization,
                ContactsContract.MimetypeId.Organization, values, contact.OrganizationDataId, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(contact.Website))
        {
            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["data1"] = ContentValue.Str(contact.Website.Trim()),
                ["data2"] = ContentValue.Int(contact.WebsiteType)
            };

            await UpsertSingleRowAsync(rawContactId, ContactsContract.Mimetype.Website,
                ContactsContract.MimetypeId.Website, values, contact.WebsiteDataId, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(contact.Birthday))
        {
            var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
            {
                ["data1"] = ContentValue.Str(contact.Birthday.Trim()),
                ["data2"] = ContentValue.Int(ContactsContract.EventType.Birthday)
            };

            await UpsertSingleRowAsync(rawContactId, ContactsContract.Mimetype.Event,
                ContactsContract.MimetypeId.Event, values, contact.BirthdayDataId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Обновляет строку по известному dataId, иначе вставляет новую.
    /// Возвращает идентификатор строки в таблице data (нужен, чтобы не удалить только что созданную запись).
    /// </summary>
    private async Task<long> SaveListRowAsync(
        long rawContactId,
        string mimetype,
        long mimetypeId,
        Dictionary<string, ContentValue> values,
        long dataId,
        CancellationToken cancellationToken)
    {
        if (dataId > 0)
        {
            var update = ContentCommandBuilder.Update(ContactsContract.DataUri, values,
                ContentCommandBuilder.WhereId(dataId));
            ThrowIfFailedWithHint(await RunAsync(update, cancellationToken).ConfigureAwait(false), update);
            return dataId;
        }

        return await InsertDataRowAsync(rawContactId, mimetype, mimetypeId, values, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Обновляет «одиночную» строку поля (имя, заметка, организация…):
    /// если dataId неизвестен, строка ищется по mimetype'у, чтобы не создавать дубликат.
    /// </summary>
    /// <remarks>
    /// Ищем именно по строковому mimetype: колонка <c>mimetype_id</c> есть в AOSP, но,
    /// например, Samsung её не поддерживает («Invalid column mimetype_id»).
    /// </remarks>
    private async Task UpsertSingleRowAsync(
        long rawContactId,
        string mimetype,
        long mimetypeId,
        Dictionary<string, ContentValue> values,
        long dataId,
        CancellationToken cancellationToken)
    {
        if (dataId <= 0)
        {
            if (_knownDataIds.TryGetValue((rawContactId, mimetypeId), out var remembered) && remembered > 0)
            {
                dataId = remembered;
            }
        }

        if (dataId <= 0)
        {
            var rows = await QueryAsync(
                ContactsContract.DataUri,
                new[] { "_id", "mimetype" },
                ContentCommandBuilder.WhereRawContact(rawContactId),
                cancellationToken).ConfigureAwait(false);

            dataId = rows.FirstOrDefault(row =>
                string.Equals(row.Get("mimetype"), mimetype, StringComparison.OrdinalIgnoreCase))
                ?.GetLong("_id") ?? 0;
        }

        if (dataId > 0)
        {
            var update = ContentCommandBuilder.Update(ContactsContract.DataUri, values,
                ContentCommandBuilder.WhereId(dataId));
            ThrowIfFailedWithHint(await RunAsync(update, cancellationToken).ConfigureAwait(false), update);
            _knownDataIds[(rawContactId, mimetypeId)] = dataId;
            return;
        }

        var created = await InsertDataRowAsync(rawContactId, mimetype, mimetypeId, values, cancellationToken)
            .ConfigureAwait(false);
        if (created > 0)
        {
            // Запоминаем id, чтобы повторный вызов не создал дубликат.
            _knownDataIds[(rawContactId, mimetypeId)] = created;
        }
    }

    private async Task<long> InsertDataRowAsync(
        long rawContactId,
        string mimetype,
        long mimetypeId,
        Dictionary<string, ContentValue> values,
        CancellationToken cancellationToken)
    {
        var insertValues = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
        {
            ["raw_contact_id"] = ContentValue.Int(rawContactId),
            ["mimetype"] = ContentValue.Str(mimetype)
        };

        foreach (var pair in values)
        {
            insertValues[pair.Key] = pair.Value;
        }

        var command = ContentCommandBuilder.Insert(ContactsContract.DataUri, insertValues);
        var before = _maxDataId;
        var result = await RunAsync(command, cancellationToken).ConfigureAwait(false);
        ThrowIfFailedWithHint(result, command);

        var newId = ContentInsertResult.TryParseId(result.Output)
                    ?? await FindInsertedIdAsync(ContactsContract.DataUri, before, cancellationToken)
                        .ConfigureAwait(false) ?? 0;

        if (newId > _maxDataId)
        {
            _maxDataId = newId;
        }

        return newId;
    }

    /// <summary>Пишет одиночное текстовое поле: пустое значение удаляет строку.</summary>
    private async Task SaveSingleValueAsync(
        long rawContactId,
        string mimetype,
        long mimetypeId,
        long dataId,
        string? value,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (dataId > 0)
            {
                var delete = ContentCommandBuilder.Delete(ContactsContract.DataUri,
                    ContentCommandBuilder.WhereId(dataId));
                (await RunAsync(delete, cancellationToken).ConfigureAwait(false)).ThrowIfFailed();
            }

            return;
        }

        var values = new Dictionary<string, ContentValue>(StringComparer.Ordinal)
        {
            ["data1"] = ContentValue.Str(value.Trim())
        };

        await UpsertSingleRowAsync(rawContactId, mimetype, mimetypeId, values, dataId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Удаляет строки указанного mimetype, которых больше нет в редактируемой модели контакта.</summary>
    private async Task DeleteRemovedListRowsAsync(
        long rawContactId,
        string mimetype,
        IReadOnlyCollection<long> keepDataIds,
        CancellationToken cancellationToken,
        IReadOnlyList<long>? mergedRawContactIds = null)
    {
        var rawIds = mergedRawContactIds is { Count: > 0 }
            ? mergedRawContactIds.Distinct().ToList()
            : new List<long> { rawContactId };

        foreach (var rawId in rawIds)
        {
            var rows = await QueryAsync(
                ContactsContract.DataUri,
                new[] { "_id", "mimetype" },
                ContentCommandBuilder.WhereRawContact(rawId),
                cancellationToken).ConfigureAwait(false);

            foreach (var row in rows)
            {
                if (!string.Equals(row.Get("mimetype"), mimetype, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var id = row.GetLong("_id") ?? 0;
                if (id <= 0 || keepDataIds.Contains(id))
                {
                    continue;
                }

                var delete = ContentCommandBuilder.Delete(ContactsContract.DataUri, ContentCommandBuilder.WhereId(id));
                (await RunAsync(delete, cancellationToken).ConfigureAwait(false)).ThrowIfFailed();
            }
        }
    }

    private void ApplyDataRow(Contact contact, ContentRow row)
    {
        var mimetype = row.Get("mimetype");
        if (string.IsNullOrEmpty(mimetype))
        {
            var id = row.GetLong("mimetype_id") ?? -1;
            mimetype = ContactsContract.MimetypeId.NameOf(id);
        }

        var dataId = row.GetLong("_id") ?? 0;

        switch (mimetype)
        {
            case ContactsContract.Mimetype.Name:
                if (contact.NameDataId == 0)
                {
                    contact.NameDataId = dataId;
                }

                var nameD1 = TrimOrNull(row.Get("data1"));
                var nameD2 = TrimOrNull(row.Get("data2"));
                var nameD3 = TrimOrNull(row.Get("data3"));
                var nameD4 = TrimOrNull(row.Get("data4"));

                if (!string.IsNullOrEmpty(nameD4))
                {
                    // Классический AOSP: data4 — полное имя.
                    _aospNameVotes++;
                    contact.FirstName ??= nameD1;
                    contact.LastName ??= nameD2;
                    contact.MiddleName ??= nameD3;
                    contact.Prefix ??= TrimOrNull(row.Get("data5"));
                    contact.Suffix ??= TrimOrNull(row.Get("data6"));

                    if (string.IsNullOrWhiteSpace(contact.DisplayName))
                    {
                        contact.DisplayName = nameD4;
                    }

                    break;
                }

                // Samsung хранит иначе: data1 — полное имя, data2 — имя, data3 — фамилия.
                if (!string.IsNullOrEmpty(nameD1) &&
                    (nameD1 == TrimOrNull(contact.DisplayName) ||
                     (nameD2 is not null && nameD1.Contains(nameD2, StringComparison.Ordinal)) ||
                     (nameD3 is not null && nameD1.Contains(nameD3, StringComparison.Ordinal))))
                {
                    _samsungNameVotes++;
                    contact.FirstName ??= nameD2;
                    contact.LastName ??= nameD3;
                    contact.Prefix ??= TrimOrNull(row.Get("data5"));
                    contact.Suffix ??= TrimOrNull(row.Get("data6"));

                    if (string.IsNullOrWhiteSpace(contact.DisplayName))
                    {
                        contact.DisplayName = nameD1;
                    }

                    break;
                }

                // Неоднозначная строка — читаем как AOSP.
                _aospNameVotes++;
                contact.FirstName ??= nameD1;
                contact.LastName ??= nameD2;
                contact.MiddleName ??= nameD3;
                break;

            case ContactsContract.Mimetype.Phone:
                var number = row.Get("data1");
                if (!string.IsNullOrWhiteSpace(number))
                {
                    var trimmed = number.Trim();
                    var type = row.GetInt("data2") ?? ContactsContract.PhoneType.Other;

                    // При склейке записей один и тот же номер может встречаться в нескольких
                    // raw_contacts — показываем его один раз.
                    if (!contact.Phones.Any(existing =>
                            existing.Type == type &&
                            NormalizePhone(existing.Number) == NormalizePhone(trimmed)))
                    {
                        contact.Phones.Add(new PhoneEntry
                        {
                            DataId = dataId,
                            Number = trimmed,
                            Type = type,
                            Label = TrimOrNull(row.Get("data3"))
                        });
                    }
                }

                break;

            case ContactsContract.Mimetype.Email:
                var address = row.Get("data1");
                if (!string.IsNullOrWhiteSpace(address))
                {
                    var trimmedAddress = address.Trim();
                    if (!contact.Emails.Any(existing =>
                            string.Equals(existing.Address, trimmedAddress, StringComparison.OrdinalIgnoreCase)))
                    {
                        contact.Emails.Add(new EmailEntry
                        {
                            DataId = dataId,
                            Address = trimmedAddress,
                            Type = row.GetInt("data2") ?? ContactsContract.EmailType.Other,
                            Label = TrimOrNull(row.Get("data3"))
                        });
                    }
                }

                break;

            case ContactsContract.Mimetype.Postal:
                contact.Addresses.Add(new PostalEntry
                {
                    DataId = dataId,
                    Type = row.GetInt("data2") ?? ContactsContract.AddressType.Other,
                    Label = TrimOrNull(row.Get("data3")),
                    Street = TrimOrNull(row.Get("data4")),
                    PoBox = TrimOrNull(row.Get("data5")),
                    Neighborhood = TrimOrNull(row.Get("data6")),
                    City = TrimOrNull(row.Get("data7")),
                    Region = TrimOrNull(row.Get("data8")),
                    PostCode = TrimOrNull(row.Get("data9")),
                    Country = TrimOrNull(row.Get("data10"))
                });
                break;

            case ContactsContract.Mimetype.Im:
                var handle = row.Get("data1");
                if (!string.IsNullOrWhiteSpace(handle))
                {
                    contact.Ims.Add(new ImEntry
                    {
                        DataId = dataId,
                        Handle = handle.Trim(),
                        Type = row.GetInt("data2") ?? ContactsContract.ImType.Other,
                        Protocol = row.Get("data5") ?? ContactsContract.ImProtocol.Custom,
                        CustomProtocol = TrimOrNull(row.Get("data6"))
                    });
                }

                break;

            case ContactsContract.Mimetype.Note:
                if (string.IsNullOrWhiteSpace(contact.Note))
                {
                    contact.Note = row.Get("data1");
                    contact.NoteDataId = dataId;
                }

                break;

            case ContactsContract.Mimetype.Nickname:
                if (string.IsNullOrWhiteSpace(contact.Nickname))
                {
                    contact.Nickname = row.Get("data1");
                    contact.NicknameDataId = dataId;
                }

                break;

            case ContactsContract.Mimetype.Organization:
                if (string.IsNullOrWhiteSpace(contact.Organization))
                {
                    contact.Organization = TrimOrNull(row.Get("data1"));
                    contact.JobTitle = TrimOrNull(row.Get("data4"));
                    contact.Department = TrimOrNull(row.Get("data5"));
                    contact.OrganizationDataId = dataId;
                }

                break;

            case ContactsContract.Mimetype.Website:
                contact.Website = TrimOrNull(row.Get("data1"));
                contact.WebsiteType = row.GetInt("data2") ?? ContactsContract.WebsiteType.Homepage;
                contact.WebsiteDataId = dataId;
                break;

            default:
                // События: у Samsung и части прошивок mimetype называется contact_event.
                if (ContactsContract.IsEventMimetype(mimetype) && string.IsNullOrWhiteSpace(contact.Birthday))
                {
                    var eventType = row.GetInt("data2") ?? ContactsContract.EventType.Birthday;
                    if (eventType is ContactsContract.EventType.Birthday
                        or ContactsContract.EventType.Anniversary
                        or 0)
                    {
                        contact.Birthday = TrimOrNull(row.Get("data1"));
                        contact.BirthdayDataId = dataId;
                    }
                }

                break;

            case ContactsContract.Mimetype.GroupMembership:
                if (row.GetLong("data1") is { } groupId && groupId > 0)
                {
                    contact.GroupIds.Add(groupId);
                }

                break;
        }
    }

    /// <summary>
    /// Находит идентификатор только что вставленной строки: запрашивает строки с _id больше
    /// известного максимума. Используется, когда провайдер не вернул URI новой записи.
    /// </summary>
    private async Task<long?> FindInsertedIdAsync(string uri, long knownMaxId, CancellationToken cancellationToken)
    {
        var rows = await QueryAsync(
            uri,
            new[] { "_id" },
            where: "_id > " + knownMaxId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            cancellationToken,
            sort: "_id ASC").ConfigureAwait(false);

        var candidates = rows
            .Select(row => row.GetLong("_id"))
            .Where(id => id is > 0)
            .Select(id => id!.Value)
            .OrderByDescending(id => id)
            .ToList();

        return candidates.Count == 0 ? null : candidates[0];
    }

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Нормализация номера для поля data4 (цифры, «+», «*», «#»).</summary>
    public static string NormalizePhone(string? number)
    {
        if (string.IsNullOrWhiteSpace(number))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(number.Length);
        foreach (var c in number)
        {
            if (char.IsDigit(c) || c is '+' or '*' or '#' or ',' or ';')
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static string NormalizePhoneOrNull(string? number)
    {
        var normalized = NormalizePhone(number);
        return normalized.Length == 0 ? string.Empty : normalized;
    }

    internal static string FormatInvariant(long value) => value.ToString(CultureInfo.InvariantCulture);
}
