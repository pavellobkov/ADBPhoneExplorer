using System.Globalization;
using System.Text;
using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Models;

namespace ADBPhoneExplorer.Core.ImportExport;

/// <summary>Contact export to vCard 3.0 (compatible with Android, Google Contacts, MPE).</summary>
public static class VCardWriter
{
    /// <summary>Serializes contacts into a single vCard file.</summary>
    public static string Write(IEnumerable<Contact> contacts)
    {
        var sb = new StringBuilder();
        foreach (var contact in contacts)
        {
            sb.Append(WriteSingle(contact));
        }

        return sb.ToString();
    }

    /// <summary>Serializes a single contact.</summary>
    /// <summary>Maximum length of a physical line, in octets (RFC 2426, section 2.6).</summary>
    private const int FoldLimit = 75;

    public static string WriteSingle(Contact contact)
    {
        var sb = new StringBuilder();
        sb.Append("BEGIN:VCARD\r\n");
        sb.Append("VERSION:3.0\r\n");

        var display = contact.EffectiveDisplayName;
        AppendFolded(sb, "FN:" + Escape(display));
        AppendFolded(sb, "N:" + string.Join(';',
            Escape(contact.LastName ?? string.Empty),
            Escape(contact.FirstName ?? string.Empty),
            Escape(contact.MiddleName ?? string.Empty),
            Escape(contact.Prefix ?? string.Empty),
            Escape(contact.Suffix ?? string.Empty),
            string.Empty));

        if (!string.IsNullOrWhiteSpace(contact.Nickname))
        {
            AppendFolded(sb, "NICKNAME:" + Escape(contact.Nickname));
        }

        foreach (var phone in contact.Phones.Where(p => !p.IsEmpty))
        {
            var line = new StringBuilder("TEL;TYPE=").Append(PhoneTypeToken(phone.Type));
            if (!string.IsNullOrWhiteSpace(phone.Label))
            {
                line.Append(";TYPE=").Append(SanitizeToken(phone.Label));
            }

            AppendFolded(sb, line.Append(':').Append(Escape(phone.Number)).ToString());
        }

        foreach (var email in contact.Emails.Where(e => !e.IsEmpty))
        {
            AppendFolded(sb, "EMAIL;TYPE=" + EmailTypeToken(email.Type) + ":" + Escape(email.Address));
        }

        foreach (var address in contact.Addresses.Where(a => !a.IsEmpty))
        {
            AppendFolded(sb, "ADR;TYPE=" + AddressTypeToken(address.Type) + ":" + string.Join(';',
                string.Empty,                                  // pobox
                string.Empty,                                  // extended
                Escape(address.Street ?? string.Empty),
                Escape(address.City ?? string.Empty),
                Escape(address.Region ?? string.Empty),
                Escape(address.PostCode ?? string.Empty),
                Escape(address.Country ?? string.Empty)));
        }

        if (!string.IsNullOrWhiteSpace(contact.Organization) || !string.IsNullOrWhiteSpace(contact.JobTitle))
        {
            var organization = "ORG:" + Escape(contact.Organization ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(contact.Department))
            {
                organization += ";" + Escape(contact.Department);
            }

            AppendFolded(sb, organization);

            if (!string.IsNullOrWhiteSpace(contact.JobTitle))
            {
                AppendFolded(sb, "TITLE:" + Escape(contact.JobTitle!));
            }
        }

        if (!string.IsNullOrWhiteSpace(contact.Website))
        {
            AppendFolded(sb, "URL:" + Escape(contact.Website!));
        }

        if (!string.IsNullOrWhiteSpace(contact.Birthday))
        {
            AppendFolded(sb, "BDAY:" + Escape(contact.Birthday!));
        }

        foreach (var im in contact.Ims.Where(i => !i.IsEmpty))
        {
            var service = im.Protocol switch
            {
                "skype" => "SKYPE",
                "telegram" => "TELEGRAM",
                "gtalk" => "GOOGLE_TALK",
                "jabber" => "JABBER",
                "icq" => "ICQ",
                "aim" => "AIM",
                "msn" => "MSN",
                "yahoo" => "YAHOO",
                _ => "X-" + SanitizeToken(im.CustomProtocol ?? "CUSTOM")
            };

            AppendFolded(sb, "X-" + service + ":" + Escape(im.Handle));
        }

        if (!string.IsNullOrWhiteSpace(contact.Note))
        {
            AppendFolded(sb, "NOTE:" + Escape(contact.Note!));
        }

        sb.Append("END:VCARD\r\n");
        return sb.ToString();
    }

    /// <summary>
    /// Appends a logical line, folded so that no physical line is longer than
    /// <see cref="FoldLimit"/> octets; continuations start with a space (RFC 2426, 2.6).
    /// A multi-byte UTF-8 character is never split, that would corrupt the text.
    /// </summary>
    private static void AppendFolded(StringBuilder sb, string line)
    {
        if (line.Length == 0)
        {
            sb.Append("\r\n");
            return;
        }

        var current = new StringBuilder();
        var currentBytes = 0;
        var first = true;

        foreach (var rune in line.EnumerateRunes())
        {
            var size = rune.Utf8SequenceLength;
            var limit = first ? FoldLimit : FoldLimit - 1;   // a continuation keeps the leading space

            if (currentBytes + size > limit && current.Length > 0)
            {
                sb.Append(current).Append("\r\n");
                current.Clear().Append(' ');
                currentBytes = 1;
                first = false;
            }

            current.Append(rune.ToString());
            currentBytes += size;
        }

        sb.Append(current).Append("\r\n");
    }

    private static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value
            .Replace("\\", "\\\\")
            .Replace(";", "\\;")
            .Replace(",", "\\,")
            .Replace("\r\n", "\\n")
            .Replace("\n", "\\n")
            .Replace("\r", "\\n");
    }

    private static string SanitizeToken(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            sb.Append(char.IsLetterOrDigit(c) ? c : '_');
        }

        return sb.ToString();
    }

    private static string PhoneTypeToken(int type) => type switch
    {
        ContactsContract.PhoneType.Home => "HOME",
        ContactsContract.PhoneType.Work => "WORK",
        ContactsContract.PhoneType.Mobile => "CELL",
        ContactsContract.PhoneType.Fax or ContactsContract.PhoneType.FaxHome => "FAX",
        ContactsContract.PhoneType.Pager => "PAGER",
        ContactsContract.PhoneType.Car => "CAR",
        ContactsContract.PhoneType.Isdn => "ISDN",
        ContactsContract.PhoneType.Main or ContactsContract.PhoneType.CompanyMain => "VOICE",
        _ => "OTHER"
    };

    private static string EmailTypeToken(int type) => type switch
    {
        ContactsContract.EmailType.Home => "HOME",
        ContactsContract.EmailType.Work => "WORK",
        ContactsContract.EmailType.Mobile => "CELL",
        _ => "OTHER"
    };

    private static string AddressTypeToken(int type) => type switch
    {
        ContactsContract.AddressType.Home => "HOME",
        ContactsContract.AddressType.Work => "WORK",
        _ => "OTHER"
    };
}

/// <summary>Contact import from vCard 2.1/3.0.</summary>
public static class VCardReader
{
    /// <summary>Parses the text of a vCard file into a list of contacts.</summary>
    public static List<Contact> Read(string text)
    {
        var contacts = new List<Contact>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return contacts;
        }

        var lines = Unfold(text.Replace("\r\n", "\n").Replace('\r', '\n'));
        Contact? current = null;

        foreach (var line in lines)
        {
            if (line.StartsWith("BEGIN:VCARD", StringComparison.OrdinalIgnoreCase))
            {
                current = new Contact();
                continue;
            }

            if (line.StartsWith("END:VCARD", StringComparison.OrdinalIgnoreCase))
            {
                if (current is not null)
                {
                    if (string.IsNullOrWhiteSpace(current.DisplayName))
                    {
                        var composed = string.Join(' ', new[] { current.FirstName, current.LastName }
                            .Where(s => !string.IsNullOrWhiteSpace(s)));
                        if (composed.Length > 0)
                        {
                            current.DisplayName = composed;
                        }
                    }

                    contacts.Add(current);
                }

                current = null;
                continue;
            }

            if (current is null || line.Length == 0)
            {
                continue;
            }

            var separator = line.IndexOf(':');
            if (separator <= 0)
            {
                continue;
            }

            var head = line[..separator];
            var value = Unescape(line[(separator + 1)..]);

            var nameParts = head.Split(';');
            var property = nameParts[0].ToUpperInvariant();
            var parameters = nameParts.Skip(1)
                .Select(p => p.Split('=', 2))
                .Select(p => (Key: p[0].ToUpperInvariant(), Value: p.Length > 1 ? p[1] : string.Empty))
                .ToList();

            string? ParameterValue(string key) =>
                parameters.FirstOrDefault(p => p.Key == key).Value;

            var typeToken = ParameterValue("TYPE")?.ToUpperInvariant() ?? string.Empty;

            switch (property)
            {
                case "FN":
                    current.DisplayName = value;
                    break;

                case "N":
                    var parts = value.Split(';');
                    if (parts.Length > 0) current.LastName = NullIfEmpty(parts[0]);
                    if (parts.Length > 1) current.FirstName = NullIfEmpty(parts[1]);
                    if (parts.Length > 2) current.MiddleName = NullIfEmpty(parts[2]);
                    if (parts.Length > 3) current.Prefix = NullIfEmpty(parts[3]);
                    if (parts.Length > 4) current.Suffix = NullIfEmpty(parts[4]);
                    break;

                case "NICKNAME":
                    current.Nickname = value;
                    break;

                case "TEL":
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        current.Phones.Add(new PhoneEntry
                        {
                            Number = value.Trim(),
                            Type = ParsePhoneType(typeToken)
                        });
                    }

                    break;

                case "EMAIL":
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        current.Emails.Add(new EmailEntry
                        {
                            Address = value.Trim(),
                            Type = ParseEmailType(typeToken)
                        });
                    }

                    break;

                case "ADR":
                    var addressParts = value.Split(';');
                    current.Addresses.Add(new PostalEntry
                    {
                        Type = ParseAddressType(typeToken),
                        Street = addressParts.Length > 2 ? NullIfEmpty(addressParts[2]) : null,
                        City = addressParts.Length > 3 ? NullIfEmpty(addressParts[3]) : null,
                        Region = addressParts.Length > 4 ? NullIfEmpty(addressParts[4]) : null,
                        PostCode = addressParts.Length > 5 ? NullIfEmpty(addressParts[5]) : null,
                        Country = addressParts.Length > 6 ? NullIfEmpty(addressParts[6]) : null
                    });
                    break;

                case "ORG":
                    var orgParts = value.Split(';');
                    current.Organization = NullIfEmpty(orgParts[0]);
                    if (orgParts.Length > 1)
                    {
                        current.Department = NullIfEmpty(orgParts[1]);
                    }

                    break;

                case "TITLE":
                    current.JobTitle = value;
                    break;

                case "URL":
                    current.Website = value;
                    break;

                case "BDAY":
                    current.Birthday = NormalizeBirthday(value);
                    break;

                case "NOTE":
                    current.Note = value;
                    break;

                default:
                    if (property.StartsWith("X-", StringComparison.Ordinal))
                    {
                        current.Ims.Add(new ImEntry
                        {
                            Handle = value,
                            Protocol = property[2..].ToLowerInvariant() switch
                            {
                                "skype" => "skype",
                                "telegram" => "telegram",
                                "google_talk" or "gtalk" => "gtalk",
                                "jabber" or "xmpp" => "jabber",
                                "icq" => "icq",
                                "aim" => "aim",
                                "msn" => "msn",
                                "yahoo" => "yahoo",
                                var other => other
                            }
                        });
                    }

                    break;
            }
        }

        return contacts;
    }

    private static List<string> Unfold(string text)
    {
        var result = new List<string>();
        foreach (var rawLine in text.Split('\n'))
        {
            if (rawLine.Length > 0 && (rawLine[0] == ' ' || rawLine[0] == '\t') && result.Count > 0)
            {
                result[^1] += rawLine[1..];
            }
            else
            {
                result.Add(rawLine);
            }
        }

        return result;
    }

    private static string Unescape(string value)
    {
        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '\\' && i + 1 < value.Length)
            {
                var next = value[i + 1];
                i++;
                sb.Append(next switch
                {
                    'n' or 'N' => '\n',
                    _ => next
                });
                continue;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static int ParsePhoneType(string token) => token switch
    {
        "HOME" => ContactsContract.PhoneType.Home,
        "WORK" => ContactsContract.PhoneType.Work,
        "CELL" or "MOBILE" => ContactsContract.PhoneType.Mobile,
        "FAX" => ContactsContract.PhoneType.Fax,
        "PAGER" => ContactsContract.PhoneType.Pager,
        _ => ContactsContract.PhoneType.Other
    };

    private static int ParseEmailType(string token) => token switch
    {
        "HOME" => ContactsContract.EmailType.Home,
        "WORK" => ContactsContract.EmailType.Work,
        "CELL" or "MOBILE" => ContactsContract.EmailType.Mobile,
        _ => ContactsContract.EmailType.Other
    };

    private static int ParseAddressType(string token) => token switch
    {
        "HOME" => ContactsContract.AddressType.Home,
        "WORK" => ContactsContract.AddressType.Work,
        _ => ContactsContract.AddressType.Other
    };

    /// <summary>Normalizes the birthday to the <c>yyyy-MM-dd</c> format (or <c>--MM-dd</c>).</summary>
    private static string? NormalizeBirthday(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        // 1990-05-17, 19900517, 1990-05-17T00:00:00Z, --05-17
        var datePart = trimmed.Split('T')[0];
        if (datePart.Length == 8 && datePart.All(char.IsDigit))
        {
            return $"{datePart[..4]}-{datePart[4..6]}-{datePart[6..8]}";
        }

        if (DateTime.TryParse(datePart, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return trimmed;
    }
}

/// <summary>Contact export and import in CSV (compatible with Excel/MyPhoneExplorer).</summary>
public static class CsvContacts
{
    public static readonly string[] Header =
    {
        "Name", "First name", "Last name", "Mobile", "Mobile 2", "Home", "Work", "Fax",
        "Email", "Email 2", "Organization", "Title", "Street", "City", "Region",
        "Post code", "Country", "Birthday", "Website", "Note", "Account"
    };

    public static string Write(IEnumerable<Contact> contacts)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', Header.Select(Escape)));

        foreach (var contact in contacts)
        {
            var mobiles = contact.Phones.Where(p => p.Type == ContactsContract.PhoneType.Mobile).ToList();
            var columns = new[]
            {
                contact.EffectiveDisplayName,
                contact.FirstName ?? string.Empty,
                contact.LastName ?? string.Empty,
                mobiles.ElementAtOrDefault(0)?.Number ?? string.Empty,
                mobiles.ElementAtOrDefault(1)?.Number ?? string.Empty,
                contact.Phones.FirstOrDefault(p => p.Type == ContactsContract.PhoneType.Home)?.Number ?? string.Empty,
                contact.Phones.FirstOrDefault(p => p.Type == ContactsContract.PhoneType.Work)?.Number ?? string.Empty,
                contact.Phones.FirstOrDefault(p => p.Type is ContactsContract.PhoneType.Fax or ContactsContract.PhoneType.FaxHome)?.Number ?? string.Empty,
                contact.Emails.ElementAtOrDefault(0)?.Address ?? string.Empty,
                contact.Emails.ElementAtOrDefault(1)?.Address ?? string.Empty,
                contact.Organization ?? string.Empty,
                contact.JobTitle ?? string.Empty,
                contact.Addresses.FirstOrDefault()?.Street ?? string.Empty,
                contact.Addresses.FirstOrDefault()?.City ?? string.Empty,
                contact.Addresses.FirstOrDefault()?.Region ?? string.Empty,
                contact.Addresses.FirstOrDefault()?.PostCode ?? string.Empty,
                contact.Addresses.FirstOrDefault()?.Country ?? string.Empty,
                contact.Birthday ?? string.Empty,
                contact.Website ?? string.Empty,
                contact.Note ?? string.Empty,
                contact.AccountDisplay
            };

            sb.AppendLine(string.Join(';', columns.Select(Escape)));
        }

        return sb.ToString();
    }

    public static List<Contact> Read(string text)
    {
        var result = new List<Contact>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        var rows = ParseCsv(text, ';');
        if (rows.Count == 0)
        {
            return result;
        }

        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        var indexOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < header.Count; i++)
        {
            indexOf[header[i]] = i;
        }

        string Cell(IReadOnlyList<string> row, string column)
        {
            if (!indexOf.TryGetValue(column, out var index) || index >= row.Count)
            {
                return string.Empty;
            }

            return row[index]?.Trim() ?? string.Empty;
        }

        foreach (var row in rows.Skip(1))
        {
            if (row.Count == 0 || row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var contact = new Contact
            {
                DisplayName = NullIfEmpty(Cell(row, "name")),
                FirstName = NullIfEmpty(Cell(row, "first name")),
                LastName = NullIfEmpty(Cell(row, "last name")),
                Organization = NullIfEmpty(Cell(row, "organization")),
                JobTitle = NullIfEmpty(Cell(row, "title")),
                Birthday = NullIfEmpty(Cell(row, "birthday")),
                Website = NullIfEmpty(Cell(row, "website")),
                Note = NullIfEmpty(Cell(row, "note"))
            };

            AddPhone(contact, Cell(row, "mobile"), ContactsContract.PhoneType.Mobile);
            AddPhone(contact, Cell(row, "mobile 2"), ContactsContract.PhoneType.Mobile);
            AddPhone(contact, Cell(row, "home"), ContactsContract.PhoneType.Home);
            AddPhone(contact, Cell(row, "work"), ContactsContract.PhoneType.Work);
            AddPhone(contact, Cell(row, "fax"), ContactsContract.PhoneType.Fax);

            AddEmail(contact, Cell(row, "email"), ContactsContract.EmailType.Home);
            AddEmail(contact, Cell(row, "email 2"), ContactsContract.EmailType.Work);

            var street = NullIfEmpty(Cell(row, "street"));
            var city = NullIfEmpty(Cell(row, "city"));
            var region = NullIfEmpty(Cell(row, "region"));
            var postCode = NullIfEmpty(Cell(row, "post code"));
            var country = NullIfEmpty(Cell(row, "country"));

            if (street is not null || city is not null || region is not null ||
                postCode is not null || country is not null)
            {
                contact.Addresses.Add(new PostalEntry
                {
                    Type = ContactsContract.AddressType.Home,
                    Street = street,
                    City = city,
                    Region = region,
                    PostCode = postCode,
                    Country = country
                });
            }

            if (string.IsNullOrWhiteSpace(contact.DisplayName))
            {
                contact.DisplayName = string.Join(' ', new[] { contact.FirstName, contact.LastName }
                    .Where(s => !string.IsNullOrWhiteSpace(s)));
            }

            result.Add(contact);
        }

        return result;
    }

    private static void AddPhone(Contact contact, string value, int type)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            contact.Phones.Add(new PhoneEntry { Number = value.Trim(), Type = type });
        }
    }

    private static void AddEmail(Contact contact, string value, int type)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            contact.Emails.Add(new EmailEntry { Address = value.Trim(), Type = type });
        }
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Escape(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Contains(';') || text.Contains('"') || text.Contains('\n') || text.Contains('\r'))
        {
            return '"' + text.Replace("\"", "\"\"") + '"';
        }

        return text;
    }

    private static List<List<string>> ParseCsv(string text, char separator)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        cell.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    cell.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case '"':
                    inQuotes = true;
                    break;
                case '\r':
                    break;
                case '\n':
                    row.Add(cell.ToString());
                    cell.Clear();
                    rows.Add(row);
                    row = new List<string>();
                    break;
                default:
                    if (c == separator)
                    {
                        row.Add(cell.ToString());
                        cell.Clear();
                    }
                    else
                    {
                        cell.Append(c);
                    }

                    break;
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }

        return rows;
    }
}
