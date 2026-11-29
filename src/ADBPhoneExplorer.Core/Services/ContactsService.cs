using System.Globalization;
using System.Text;
using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>
/// Reading and writing contacts through the Android content provider
/// (<c>content://com.android.contacts</c>).
/// Every operation goes through <see cref="IDeviceTransport"/>, i.e. in practice through <c>adb shell content ...</c>.
/// </summary>
public sealed class ContactsService : ContentRepository
{
    /// <summary>
    /// Remembers data ids of "single" fields (name, note, organization…) so a single session
    /// Remembers data ids of "single" fields (name, note, organization…) so a single session
    /// does not re-read the data table and does not create duplicate rows.
    private readonly Dictionary<(long RawContactId, long MimetypeId), long> _knownDataIds = new();

    /// <summary>Highest known _id in raw_contacts (needed when the firmware prints no URI).</summary>
    private long _maxRawContactId;

    /// <summary>Highest known _id in the data table.</summary>
    private long _maxDataId;

    /// <summary>How the firmware stores the name: like AOSP or its own way (Samsung).</summary>
    private NameLayout _nameLayout = NameLayout.Unknown;

    private int _aospNameVotes;
    private int _samsungNameVotes;

    /// <summary>Layout of the mimetype=name row on the concrete firmware.</summary>
    private enum NameLayout
    {
        Unknown = 0,

        /// <summary>AOSP: data1 — given name, data2 — family name, data3 — middle name, data4 — full name.</summary>
        Aosp = 1,

        /// <summary>Samsung: data1 — full name, data2 — given name, data3 — family name, data4 is empty.</summary>
        Samsung = 2
    }

    public ContactsService(IDeviceTransport transport)
        : base(transport)
    {
    }

    /// <summary>
    /// Reads all contacts: <c>raw_contacts</c> first, then all <c>data</c> rows in batches.
    /// </summary>
    /// <param name="progress">Progress reports.</param>
    /// <param name="cancellationToken">Operation cancellation.</param>
    /// <param name="includeAppContacts">
    /// Include contacts of third-party applications (Telegram, WhatsApp, Viber…).
    /// By default only the phone address book is loaded — same as MyPhoneExplorer.
    /// </param>
    public async Task<IReadOnlyList<Contact>> GetContactsAsync(
        IProgress<ProgressReport>? progress = null,
        CancellationToken cancellationToken = default,
        bool includeAppContacts = false,
        Action<IReadOnlyList<Contact>>? onPartial = null)
    {
        progress?.Report(new ProgressReport(Loc.T("Чтение списка контактов (raw_contacts)…"), 5));

        // The deleted=0 filter cuts off contacts waiting for a delete sync.
        // Very old firmware may not have the column — then the query is retried without the condition.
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

        // Android merges several raw_contacts into one contact (contact_id): a phone number from
        // the address book + a Telegram profile + WhatsApp. One row per
        // contact_id is shown, otherwise the list has duplicates (Samsung: 3928 rows = 1604 contacts).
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

        // Data is read in chunks of raw contacts instead of the whole address book at once: the
        // memory peak is lower and already read contacts can go to the table right away (onPartial).
        // A chunk is a set of whole contacts: the "primary row" data is parsed first,
        // so the order inside a contact is preserved.
        var allContacts = byContactId.Values
            .OrderBy(c => c.ContactId)
            .ToList();

        var loadedContacts = 0;
        var loadedContactIds = new HashSet<long>();
        var chunkContacts = new List<Contact>();
        var chunkRawIds = new List<long>();

        async Task ReadChunkAsync()
        {
            cancellationToken.ThrowIfCancellationRequested();

            var inClause = "raw_contact_id IN (" +
                           string.Join(",", chunkRawIds.Distinct()) + ")";

            List<ContentRow> dataRows;
            try
            {
                dataRows = await QueryAsync(
                    ContactsContract.DataUri,
                    ContactsContract.DataProjection,
                    inClause + " AND " + ContactsContract.ReadableMimetypeWhere,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (DeviceCommandException)
            {
                // Unlikely, but exotic firmware may reject the mimetype filter.
                dataRows = await QueryAsync(
                    ContactsContract.DataUri,
                    ContactsContract.DataProjection,
                    inClause,
                    cancellationToken).ConfigureAwait(false);
            }

            // The primary row is processed first — its name and fields are the authoritative ones.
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

            foreach (var contact in chunkContacts)
            {
                if (contact.ContactId is { } contactId)
                {
                    loadedContactIds.Add(contactId);
                }
            }

            loadedContacts += chunkContacts.Count;
            var percent = allContacts.Count == 0
                ? 95
                : 35 + (int)(60.0 * loadedContacts / allContacts.Count);
            progress?.Report(new ProgressReport(
                Loc.T("Чтение контактов: {0} из {1}", loadedContacts, allContacts.Count),
                Math.Min(95, percent)));

            // Only already read contacts are shown: the table fills up as the read progresses.
            onPartial?.Invoke(BuildResultList(byContactId, loadedContactIds));
        }

        foreach (var contact in allContacts)
        {
            // The IN-list size is limited, not the contact count: one contact
            // may have several raw rows (address book + a messenger profile).
            if (chunkContacts.Count > 0 && chunkRawIds.Count + contact.MergedRawContactIds.Count > ContactsReadRawIdLimit)
            {
                await ReadChunkAsync().ConfigureAwait(false);
                chunkContacts.Clear();
                chunkRawIds.Clear();
            }

            chunkContacts.Add(contact);
            chunkRawIds.AddRange(contact.MergedRawContactIds);
        }

        if (chunkContacts.Count > 0)
        {
            await ReadChunkAsync().ConfigureAwait(false);
            chunkContacts.Clear();
            chunkRawIds.Clear();
        }

        // Detect the name layout once so new contacts are written correctly.
        if (_samsungNameVotes > _aospNameVotes && _samsungNameVotes >= 3)
        {
            _nameLayout = NameLayout.Samsung;
        }
        else if (_aospNameVotes > 0 && _aospNameVotes >= _samsungNameVotes)
        {
            _nameLayout = NameLayout.Aosp;
        }

        progress?.Report(new ProgressReport(Loc.T("Формирование списка…"), 95));

        var result = BuildResultList(byContactId);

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

    /// <summary>How many raw contacts to read per chunk (limits the IN-list size).</summary>
    private const int ContactsReadRawIdLimit = 400;

    /// <summary>Builds the displayed contact list from the already read ones.</summary>
    /// <param name="byContactId">All collected contacts.</param>
    /// <param name="onlyContactIds">Restrict to these contacts (for incremental loading).</param>
    private static List<Contact> BuildResultList(Dictionary<long, Contact> byContactId, HashSet<long>? onlyContactIds = null) =>
        byContactId.Values
            .Where(c => onlyContactIds is null || (c.ContactId is { } id && onlyContactIds.Contains(id)))
            .Where(c => c.EffectiveDisplayName.Length > 0 || c.Phones.Count > 0 || c.Emails.Count > 0)
            .OrderBy(c => c.SortName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>Re-reads a single contact (e.g. after saving).</summary>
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

    /// <summary>Reads contact groups.</summary>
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
    /// Determines the account contacts can be written to.
    /// On most firmware this is the phone local account, but its name depends on the vendor,
    /// so the account is derived from the existing raw_contacts.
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
            // The provider may be unavailable or empty — then the local account is used.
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
    /// Creates a contact: a row in <c>raw_contacts</c>, then rows in <c>data</c> for every field.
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

        // AOSP prints the URI of the new row, Samsung (and some other firmware) does not.
        // In that case the appeared row is looked up by increasing _id.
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
    /// Updates an existing contact, sending <b>only the changed</b> fields to the phone.
    /// </summary>
    /// <param name="contact">The contact after editing.</param>
    /// <param name="original">
    /// The contact before editing (the one opened in the editor). It allows comparing fields
    /// and not issuing dozens of commands per save: on slow firmware every command
    /// takes up to 1–2 seconds.
    /// </param>
    /// <param name="progress">Progress reports.</param>
    /// <param name="cancellationToken">Operation cancellation.</param>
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

        // No original state passed — read the contact from the phone,
        // otherwise the before/after comparison fails and nothing is sent.
        original ??= await GetContactAsync(contact.RawContactId, cancellationToken).ConfigureAwait(false)
                     ?? contact;

        progress?.Report(new ProgressReport(Loc.T("Сохранение полей…", 5), 5));

        // Errors of individual fields must not cancel saving of the others:
        // for example, Samsung rejects values containing a colon.
        var failures = new List<string>();

        // "Favorite" is stored in raw_contacts — sent only when it changed.
        if (contact.Starred != original.Starred || original.RawContactId != contact.RawContactId)
        {
            var starCommand = ContentCommandBuilder.Update(
                ContactsContract.RawContactsUri,
                new Dictionary<string, ContentValue> { ["starred"] = ContentValue.Int(contact.Starred ? 1 : 0) },
                ContentCommandBuilder.WhereId(contact.RawContactId));

            await TryStepAsync(Loc.T("Избранное"), starCommand, failures, cancellationToken).ConfigureAwait(false);
        }

        var changedFields = 0;

        // ---- Name ----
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

        // ---- Phone numbers ----
        changedFields += await SyncPhonesAsync(contact, original, progress, changedFields, failures, cancellationToken)
            .ConfigureAwait(false);

        // ---- E-mail ----
        changedFields += await SyncEmailsAsync(contact, original, progress, changedFields, failures, cancellationToken)
            .ConfigureAwait(false);

        // ---- Addresses ----
        changedFields += await SyncAddressesAsync(contact, original, progress, changedFields, failures, cancellationToken)
            .ConfigureAwait(false);

        // ---- Messengers ----
        changedFields += await SyncImsAsync(contact, original, progress, changedFields, failures, cancellationToken)
            .ConfigureAwait(false);

        // ---- Single fields ----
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

        // If something was not saved — report it, but the other fields are already written.
        if (failures.Count > 0)
        {
            throw new ContactSaveException(
                Loc.T("Не удалось сохранить поля: {0}.\nОстальные данные сохранены — они уже на телефоне.",
                    string.Join("; ", failures)),
                failures);
        }
    }

    /// <summary>Synchronizes phone numbers: update/insert/delete only for changes.</summary>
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

    /// <summary>Deletes rows that are gone from the model (by data ids known from the "before" state).</summary>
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

    /// <summary>Updates a single field only when the value changed.</summary>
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

    /// <summary>Runs one save step, recording the error instead of throwing it.</summary>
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
    /// Deletes a contact together with all merged raw rows (like "Delete" in the Android
    /// contacts application).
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

    /// <summary>Deletes a contact (the raw_contacts row together with all its fields).</summary>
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

    /// <summary>Adds a contact to a group (a mimetype=group_membership row in the data table).</summary>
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
        // An aggregated contact may keep its fields in different raw rows:
        // when deleting fields all of them must be inspected, otherwise a "deleted" number comes back after sync.
        var mergedIds = contact.MergedRawContactIds.Count > 0
            ? contact.MergedRawContactIds.Distinct().ToArray()
            : new[] { rawContactId };

        // ---- Name (single row) ----
        var display = contact.EffectiveDisplayName;
        if (display.Length > 0 ||
            !string.IsNullOrWhiteSpace(contact.FirstName) ||
            !string.IsNullOrWhiteSpace(contact.LastName))
        {
            var nameValues = new Dictionary<string, ContentValue>(StringComparer.Ordinal);

            if (_nameLayout == NameLayout.Samsung)
            {
                // Samsung: full name in data1, given name in data2, family name in data3.
                nameValues["data1"] = ContentValue.Str(display);
                nameValues["data2"] = ContentValue.Str(contact.FirstName ?? string.Empty);
                nameValues["data3"] = ContentValue.Str(contact.LastName ?? string.Empty);
            }
            else
            {
                // AOSP: data1 — given name, data2 — family name, data3 — middle name, data4 — full name.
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

        // ---- Phone numbers ----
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

        // ---- Addresses and messengers ----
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

        // ---- Single fields ----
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
    /// Updates the row by a known data id, otherwise inserts a new one.
    /// Returns the row identifier in the data table (needed to avoid deleting a row that was just created).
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
    /// Updates a "single" field row (name, note, organization…):
    /// when the data id is unknown the row is looked up by mimetype to avoid creating a duplicate.
    /// </summary>
    /// <remarks>
    /// The lookup uses the string mimetype: the <c>mimetype_id</c> column exists in AOSP but,
    /// for example, Samsung does not support it ("Invalid column mimetype_id").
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
            // Remember the id so a repeated call does not create a duplicate.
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

    /// <summary>Writes a single text field: an empty value deletes the row.</summary>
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

    /// <summary>Deletes rows of the given mimetype that are gone from the edited contact model.</summary>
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
                    // Classic AOSP: data4 is the full name.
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

                // Samsung stores it differently: data1 — full name, data2 — given name, data3 — family name.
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

                // Ambiguous row — read as AOSP.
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

                    // When records are merged the same number may appear in several
                    // raw_contacts — show it once.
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
                // Events: on Samsung and some firmware the mimetype is called contact_event.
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
    /// Finds the identifier of the row just inserted: queries rows with _id greater than the
    /// known maximum. Used when the provider returned no URI for the new record.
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

    /// <summary>Normalizes a number for the data4 field (digits, "+", "*", "#").</summary>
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
