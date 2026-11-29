using System.Text;
using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.ImportExport;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Models;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>
/// Import of a batch of contacts through the phone's own contacts application.
/// </summary>
/// <remarks>
/// The shell command <c>content insert</c> cannot carry a value with a colon: the
/// <c>--bind key:type:value</c> argument is split on every colon, and the tool answers
/// «Binding not well formed: data1:s:…: …» (an address or a note like «Участковый: Гусейнов» is
/// enough). The contacts application writes through the content provider directly, so a vCard file
/// pushed to the phone and opened with an intent imports such contacts correctly — and much faster
/// than one shell command per field.
/// </remarks>
public sealed class ContactsVCardImporter
{
    /// <summary>Where the temporary file is placed on the phone.</summary>
    private const string RemoteDirectory = "/sdcard/Download";

    private readonly IDeviceTransport _transport;

    /// <summary>Cache of the resolved component (empty string when nothing was found).</summary>
    private string? _resolvedComponent;

    public ContactsVCardImporter(IDeviceTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    /// <summary>Path of the pushed file (for diagnostics).</summary>
    public string? LastRemotePath { get; private set; }

    /// <summary>The activity of the contacts application that was started (for diagnostics).</summary>
    public string? LastComponent { get; private set; }

    /// <summary>The MediaStore URI of the pushed file (null on old systems).</summary>
    public string? LastContentUri { get; private set; }

    /// <summary>
    /// Makes the pushed file visible in MediaStore and returns its content URI, so that other
    /// applications can read it on Android 13+ ("file://" is not readable there).
    /// </summary>
    private async Task<string?> ResolveContentUriAsync(
        string remotePath,
        string fileName,
        CancellationToken cancellationToken)
    {
        try
        {
            await _transport.ExecuteAsync(
                "am broadcast -a android.intent.action.MEDIA_SCANNER_SCAN_FILE -d " +
                ShellQuote.QuoteIfNeeded("file://" + remotePath),
                cancellationToken).ConfigureAwait(false);

            // The media scanner needs a moment to index the file.
            for (var attempt = 0; attempt < 5; attempt++)
            {
                await Task.Delay(600, cancellationToken).ConfigureAwait(false);

                var query = await _transport.ExecuteAsync(
                    "content query --uri content://media/external/file --projection _id --where " +
                    ShellQuote.QuoteIfNeeded($"_display_name='{fileName}'"),
                    cancellationToken).ConfigureAwait(false);

                var id = (query.Output ?? string.Empty)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => line.Trim())
                    .Where(line => line.StartsWith("Row:", StringComparison.Ordinal))
                    .Select(line => line.Split("_id=", StringSplitOptions.None).ElementAtOrDefault(1)?
                        .Split(',')[0].Trim())
                    .LastOrDefault(value => !string.IsNullOrEmpty(value));

                if (!string.IsNullOrEmpty(id))
                {
                    return "content://media/external/file/" + id;
                }
            }
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Fall back to file:// (older Android versions accept it).
        }

        return null;
    }

    /// <summary>
    /// Pushes the contacts as a vCard file and opens it in the contacts application.
    /// The user confirms the import on the phone.
    /// </summary>
    /// <returns>The answer of the phone (the intent output).</returns>
    public async Task<string> ImportAsync(
        IReadOnlyList<Contact> contacts,
        CancellationToken cancellationToken = default)
    {
        if (contacts.Count == 0)
        {
            return string.Empty;
        }

        var vcard = VCardWriter.Write(contacts);
        var fileName = "adbpe-import-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") +
                       "-" + Guid.NewGuid().ToString("N")[..6] + ".vcf";
        var remotePath = RemoteDirectory + "/" + fileName;
        var localPath = Path.Combine(Path.GetTempPath(), fileName);

        try
        {
            await File.WriteAllTextAsync(localPath, vcard, new UTF8Encoding(false), cancellationToken)
                .ConfigureAwait(false);

            await _transport.PushFileAsync(localPath, remotePath, cancellationToken).ConfigureAwait(false);
            LastRemotePath = remotePath;

            // The intent names the contacts application explicitly: without it Android shows the
            // "open with" chooser (file managers also register for text/x-vcard).
            var component = await ResolveImportComponentAsync(cancellationToken).ConfigureAwait(false);
            LastComponent = component;

            // Since Android 13 a "file://" URI is not readable by another application (the contacts
            // app has no storage permission any more), it answers "cannot read the file". A
            // MediaStore URI plus an explicit read grant works; the file:// form stays as a fallback
            // for older systems.
            var contentUri = await ResolveContentUriAsync(remotePath, fileName, cancellationToken).ConfigureAwait(false);
            LastContentUri = contentUri;

            var data = contentUri ?? "file://" + remotePath;
            var command = "am start -W -a android.intent.action.VIEW -d " +
                          ShellQuote.QuoteIfNeeded(data) +
                          " -t text/x-vcard" +
                          (contentUri is null ? string.Empty : " --grant-read-uri-permission") +
                          (component is null ? string.Empty : " -n " + component);
            var result = await _transport.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);

            if (!result.Success)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.Output)
                    ? Loc.T("Телефон не открыл файл импорта.")
                    : result.Output.Trim());
            }

            return result.Output.Trim();
        }
        finally
        {
            if (File.Exists(localPath))
            {
                File.Delete(localPath);
            }
        }
    }

    /// <summary>
    /// Waits until the contact count on the phone grows (the user confirms the import there).
    /// </summary>
    /// <param name="expected">How many contacts the file contains.</param>
    /// <param name="timeout">How long to wait for the confirmation.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>How many contacts the phone has more than before.</returns>
    public async Task<int> WaitForImportAsync(
        int expected,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var before = await CountContactsAsync(cancellationToken).ConfigureAwait(false);
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(2000, cancellationToken).ConfigureAwait(false);

            var now = await CountContactsAsync(cancellationToken).ConfigureAwait(false);
            if (now < 0)
            {
                return -1;  // the list cannot be read — nothing to compare
            }

            var added = now - before;
            if (added >= expected)
            {
                return added;
            }
        }

        var final = await CountContactsAsync(cancellationToken).ConfigureAwait(false);
        return final < 0 || before < 0 ? -1 : Math.Max(0, final - before);
    }

    /// <summary>Number of contacts on the phone, or -1 when it cannot be read.</summary>
    private async Task<int> CountContactsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await _transport.ExecuteAsync(
                "content query --uri content://com.android.contacts/raw_contacts --projection _id",
                cancellationToken).ConfigureAwait(false);

            if (!result.Success)
            {
                return -1;
            }

            return (result.Output ?? string.Empty)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Count(line => line.TrimStart().StartsWith("Row:", StringComparison.Ordinal));
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return -1;
        }
    }

    /// <summary>
    /// Finds the activity of the phone's contacts application that imports a vCard file.
    /// </summary>
    /// <returns>"package/activity" or <c>null</c> when nothing suitable is found.</returns>
    public async Task<string?> ResolveImportComponentAsync(CancellationToken cancellationToken = default)
    {
        if (_resolvedComponent is not null)
        {
            return _resolvedComponent.Length == 0 ? null : _resolvedComponent;
        }

        var result = await _transport.ExecuteAsync(
            "cmd package query-activities -a android.intent.action.VIEW -t text/x-vcard",
            cancellationToken).ConfigureAwait(false);

        string? package = null;
        string? activity = null;

        // Each activity in the output is described by "name=…" followed by "packageName=…",
        // so the name seen last is paired with the package that comes after it.
        string? lastName = null;

        foreach (var raw in (result.Output ?? string.Empty).Split('\n'))
        {
            var line = raw.Trim();

            if (line.StartsWith("name=", StringComparison.Ordinal) && line.Contains("vcard", StringComparison.OrdinalIgnoreCase))
            {
                lastName = line["name=".Length..].Trim();
                continue;
            }

            if (line.StartsWith("packageName=", StringComparison.Ordinal))
            {
                var candidate = line["packageName=".Length..].Trim();
                if (package is null
                    && activity is null
                    && lastName is not null
                    && candidate.Contains("contacts", StringComparison.OrdinalIgnoreCase))
                {
                    package = candidate;
                    activity = lastName;
                }

                continue;
            }

            // A new activity block starts with "Activity #n:" — forget the pending name.
            if (line.StartsWith("Activity #", StringComparison.Ordinal))
            {
                lastName = null;
            }
        }

        _resolvedComponent = package is not null && activity is not null
            ? $"{package}/{activity}"
            : string.Empty;

        return _resolvedComponent.Length == 0 ? null : _resolvedComponent;
    }

    /// <summary>
    /// true when at least one value contains a colon — such a contact cannot be created with
    /// <c>content insert</c> and has to go through the contacts application.
    /// </summary>
    public static bool NeedsVCardImport(Contact contact) =>
        Values(contact).Any(value => value.Contains(':', StringComparison.Ordinal));

    /// <summary>All text values of the contact that are written to the phone.</summary>
    public static IEnumerable<string> Values(Contact contact)
    {
        foreach (var value in new[]
                 {
                     contact.FirstName, contact.MiddleName, contact.LastName, contact.Prefix,
                     contact.Suffix, contact.Nickname, contact.DisplayName, contact.Note,
                     contact.Organization, contact.JobTitle, contact.Department, contact.Website
                 })
        {
            if (!string.IsNullOrEmpty(value))
            {
                yield return value;
            }
        }

        foreach (var phone in contact.Phones)
        {
            if (!string.IsNullOrEmpty(phone.Number))
            {
                yield return phone.Number;
            }

            if (!string.IsNullOrEmpty(phone.Label))
            {
                yield return phone.Label;
            }
        }

        foreach (var email in contact.Emails)
        {
            if (!string.IsNullOrEmpty(email.Address))
            {
                yield return email.Address;
            }
        }

        foreach (var address in contact.Addresses)
        {
            foreach (var part in new[] { address.Street, address.City, address.Region, address.PostCode, address.Country })
            {
                if (!string.IsNullOrEmpty(part))
                {
                    yield return part;
                }
            }
        }

        foreach (var messenger in contact.Ims)
        {
            if (!string.IsNullOrEmpty(messenger.Handle))
            {
                yield return messenger.Handle;
            }

            if (!string.IsNullOrEmpty(messenger.CustomProtocol))
            {
                yield return messenger.CustomProtocol!;
            }
        }
    }
}
