using System.Globalization;
using System.Text;
using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Simulation;

namespace ADBPhoneExplorer.Core.Simulation;

/// <summary>
/// A fully autonomous phone model: it emulates <c>adb shell</c>, the <c>content</c> utility
/// and the Android contacts provider. It is needed for the demo mode and for automated tests —
/// it allows checking the generated commands without a real device.
/// </summary>
public sealed class SimulatedPhone
{
    private readonly Dictionary<string, SimTable> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _props = new(StringComparer.Ordinal);
    private readonly List<string> _commandLog = new();

    /// <summary>Directory that plays the role of the phone's file system (/sdcard).</summary>
    private readonly string _deviceRoot;

    /// <summary>The phone's «file system» directory — for push/pull in demo mode.</summary>
    public string DeviceFileSystemRoot => _deviceRoot;

    /// <summary>
    /// Emulates firmwares (for example Samsung) that do not expose BLOBs via
    /// <c>content read</c>: the contact photo exists, but it cannot be read.
    /// </summary>
    public bool RejectBlobRead { get; set; }

    /// <summary>
    /// Call state reported by <c>dumpsys telephony.registry</c>: 0 — no call, 1 — ringing,
    /// 2 — a conversation is in progress. Tests set it to imitate a call from the computer side.
    /// </summary>
    public int CallStateValue { get; set; }

    /// <summary>Incoming number reported together with the call state.</summary>
    public string? CallNumber { get; set; }

    /// <param name="language">
    /// Language of the demo data. Defaults to Russian so the unit tests keep stable names;
    /// the application passes the current UI language so the demo looks native.
    /// </param>
    public SimulatedPhone(Language language = Language.Russian)
    {
        _deviceRoot = Path.Combine(Path.GetTempPath(), "mpe-sim-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_deviceRoot);
        CreateSchema();
        SeedData();
        LocalizeSeed(language);
    }

    /// <summary>Translates the seeded demo strings into the requested language.</summary>
    private void LocalizeSeed(Language language)
    {
        if (language == Language.Russian)
        {
            return;
        }

        var table = DemoTexts.For(language);
        if (table.Count == 0)
        {
            return;
        }

        // Fields that contain compose full names: translated word by word.
        var nameFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "display_name", "display_name_alt", "sort_key", "data4"
        };

        foreach (var data in _tables.Values)
        {
            foreach (var row in data.Rows)
            {
                foreach (var key in row.Keys.ToList())
                {
                    if (row[key] is not string value || value.Length == 0)
                    {
                        continue;
                    }

                    if (table.TryGetValue(value, out var translated))
                    {
                        row[key] = translated;
                    }
                    else if (nameFields.Contains(key))
                    {
                        var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (words.Length > 1 && words.All(word => table.ContainsKey(word)))
                        {
                            row[key] = string.Join(' ', words.Select(word => table[word]));
                            row["sort_key"] = row[key];
                        }
                    }
                }
            }
        }
    }

    /// <summary>Log of executed commands (for tests and the diagnostics window).</summary>
    public IReadOnlyList<string> CommandLog => _commandLog;

    /// <summary>All tables (for checks in tests).</summary>
    public IReadOnlyDictionary<string, SimTable> Tables => _tables;

    public string Model => _props.GetValueOrDefault("ro.product.model", "Pixel 8");

    /// <summary>Sets the value of a <c>getprop</c> property.</summary>
    public void SetProperty(string name, string value) => _props[name] = value;

    // ---------------------------------------------------------------- shell --

    /// <summary>
    /// A file on the «device» by absolute path (for example /sdcard/Download/x.bin).
    /// </summary>
    public string DevicePath(string remotePath)
    {
        var relative = remotePath.TrimStart('/');
        var full = Path.Combine(_deviceRoot, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full) ?? _deviceRoot);
        return full;
    }

    /// <summary>Executes a command line the way <c>adb shell</c> would.</summary>
    public ShellResult Execute(string command)
    {
        _commandLog.Add(command);

        // Support for a simple redirect to a file: "content read --uri ... > /sdcard/x.bin"
        var (inner, redirectPath) = SplitRedirect(command);
        if (redirectPath is not null)
        {
            var result = Execute(inner);
            var target = DevicePath(redirectPath);

            if (inner.TrimStart().StartsWith("content read", StringComparison.Ordinal))
            {
                if (RejectBlobRead)
                {
                    return new ShellResult(command,
                        "Error while accessing provider:com.android.contacts\n" +
                        "java.io.FileNotFoundException: No files supported by provider", 1);
                }

                var bytes = ReadBlob(inner);
                if (bytes is null)
                {
                    return new ShellResult(command, "Exception: java.lang.IllegalArgumentException: no BLOB in row", 1);
                }

                File.WriteAllBytes(target, bytes);
                return new ShellResult(command, string.Empty, 0);
            }

            File.WriteAllText(target, result.Output);
            return new ShellResult(command, string.Empty, result.ExitCode);
        }

        List<string> args;
        try
        {
            args = SplitCommand(command);
        }
        catch (FormatException ex)
        {
            return new ShellResult(command, "sh: syntax error: " + ex.Message, 1);
        }

        if (args.Count == 0)
        {
            return new ShellResult(command, string.Empty, 0);
        }

        var program = args[0];
        var rest = args.Skip(1).ToList();

        try
        {
            return program switch
            {
                "echo" => new ShellResult(command, string.Join(' ', rest), 0),
                "id" => new ShellResult(command, "uid=2000(shell) gid=2000(shell) groups=2000(shell)", 0),
                "whoami" => new ShellResult(command, "shell", 0),
                "getprop" => GetProp(command, rest),
                "dumpsys" => Dumpsys(command, rest),
                "wm" => Wm(command, rest),
                "df" => Df(command),
                "pm" => Pm(command, rest),
                "settings" => Settings(command, rest),
                "am" => Am(command, rest),
                // input keyevent (answer/end a call), input tap, input text — the demo phone
                // simply acknowledges the execution.
                "input" => new ShellResult(command, string.Empty, 0),
                "content" => Content(command, rest),
                "ls" => new ShellResult(command, "acct\ncache\nconfig\ndata\ndefault.prop\nsys\nsystem", 0),
                _ => new ShellResult(command, $"sh: {program}: not found", 127)
            };
        }
        catch (SimulatorError ex)
        {
            return new ShellResult(command, ex.Message, 1);
        }
    }

    /// <summary>Splits the <c>&gt; path</c> redirect off the command (outside quotes).</summary>
    private static (string Inner, string? Redirect) SplitRedirect(string command)
    {
        var quote = '\0';
        for (var i = 0; i < command.Length; i++)
        {
            var c = command[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (c is '\'' or '"')
            {
                quote = c;
                continue;
            }

            if (c == '>')
            {
                var inner = command[..i].Trim();
                var target = command[(i + 1)..].Trim().TrimStart('>').Trim();
                return (inner, target.Length == 0 ? null : target.Trim('\'', '"'));
            }
        }

        return (command, null);
    }

    /// <summary>Returns the BLOB content of a data row (contact photo) for <c>content read</c>.</summary>
    private byte[]? ReadBlob(string command)
    {
        var match = System.Text.RegularExpressions.Regex.Match(command, "content://[^\\s'\"]+");
        if (!match.Success)
        {
            return null;
        }

        var idMatch = System.Text.RegularExpressions.Regex.Match(match.Value, @"/(\d+)$");
        if (!idMatch.Success)
        {
            return null;
        }

        var id = long.Parse(idMatch.Groups[1].Value);
        var row = _tables["data"].Rows.FirstOrDefault(r => Convert.ToInt64(r["_id"]) == id);
        return row?.GetValueOrDefault("data15") as byte[];
    }

    /// <summary>Splits a command into arguments, honoring single quotes and <c>'\''</c>.</summary>
    public static List<string> SplitCommand(string command)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var hasToken = false;
        var i = 0;

        while (i < command.Length)
        {
            var c = command[i];
            if (c is '\'' or '"')
            {
                // sh supports both single and double quotes.
                var quote = c;
                hasToken = true;
                i++;
                while (i < command.Length && command[i] != quote)
                {
                    current.Append(command[i]);
                    i++;
                }

                i++; // closing quote
                continue;
            }

            if (c == '\\' && i + 1 < command.Length)
            {
                hasToken = true;
                current.Append(command[i + 1]);
                i += 2;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (hasToken)
                {
                    result.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }

                i++;
                continue;
            }

            hasToken = true;
            current.Append(c);
            i++;
        }

        if (hasToken)
        {
            result.Add(current.ToString());
        }

        return result;
    }

    // -------------------------------------------------------------- shell: misc --

    private ShellResult GetProp(string command, List<string> args)
    {
        if (args.Count == 0)
        {
            var sb = new StringBuilder();
            foreach (var pair in _props.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                sb.Append('[').Append(pair.Key).Append("]: [").Append(pair.Value).Append("]\n");
            }

            return new ShellResult(command, sb.ToString().TrimEnd('\n'), 0);
        }

        var value = _props.GetValueOrDefault(args[0], string.Empty);
        return new ShellResult(command, value, 0);
    }

    private ShellResult Dumpsys(string command, List<string> args)
    {
        if (args.FirstOrDefault() == "telephony.registry")
        {
            // The demo phone does not ring by itself: the state is "no call" unless a test
            // wants to imitate a conversation. The format is as in Android 11+.
            var state = CallStateValue.ToString(CultureInfo.InvariantCulture);
            return new ShellResult(command, string.Join('\n',
                "mCallState=" + state,
                "mCallIncomingNumber=" + (CallNumber ?? string.Empty),
                "mCallState=" + state,
                "mCallIncomingNumber=" + (CallNumber ?? string.Empty)), 0);
        }

        if (args.FirstOrDefault() != "battery")
        {
            return new ShellResult(command, string.Empty, 0);
        }

        var text = string.Join('\n',
            "Current Battery Service state:",
            "  AC powered: false",
            "  USB powered: true",
            "  Wireless powered: false",
            "  status: 2",
            "  health: 2",
            "  present: true",
            "  level: 86",
            "  scale: 100",
            "  voltage: 4305",
            "  temperature: 291",
            "  technology: Li-ion");

        return new ShellResult(command, text, 0);
    }

    private static ShellResult Wm(string command, List<string> args)
    {
        if (args.FirstOrDefault() == "size")
        {
            return new ShellResult(command, "Physical size: 1080x2400", 0);
        }

        return new ShellResult(command, string.Empty, 0);
    }

    private static ShellResult Df(string command)
    {
        var text = string.Join('\n',
            "Filesystem      1K-blocks      Used Available Use% Mounted on",
            "/dev/block/dm-42 57705472  20341504  37363968  36% /data");

        return new ShellResult(command, text, 0);
    }

    private static ShellResult Pm(string command, List<string> args)
    {
        if (args.FirstOrDefault() == "list")
        {
            var text = string.Join('\n',
                "package:com.android.contacts",
                "package:com.android.providers.contacts",
                "package:com.android.mms",
                "package:com.android.dialer",
                "package:com.android.calendar");

            return new ShellResult(command, text, 0);
        }

        return new ShellResult(command, string.Empty, 0);
    }

    private static ShellResult Settings(string command, List<string> args)
    {
        if (args.Count >= 2 && args[0] == "get")
        {
            var key = args[^1];
            var value = key switch
            {
                "android_id" => "demoAndroidId0001",
                "device_name" => "Pixel 8",
                _ => "null"
            };

            return new ShellResult(command, value, 0);
        }

        return new ShellResult(command, "null", 0);
    }

    private ShellResult Am(string command, List<string> args)
    {
        if (args.FirstOrDefault() == "start")
        {
            return new ShellResult(
                command,
                "Starting: Intent { act=android.intent.action.VIEW dat=sms: } " +
                $"\n(демо-режим: команда зафиксирована, но на реальном устройстве откроется приложение сообщений)",
                0);
        }

        return new ShellResult(command, string.Empty, 0);
    }

    // ------------------------------------------------------------ shell: content --

    private ShellResult Content(string command, List<string> args)
    {
        if (args.Count == 0)
        {
            throw new SimulatorError("Error: no command specified");
        }

        var verb = args[0].ToLowerInvariant();
        string? uri = null;
        string? projection = null;
        string? where = null;
        string? sort = null;
        var binds = new List<string>();

        for (var i = 1; i < args.Count; i++)
        {
            var token = args[i];
            switch (token)
            {
                case "--uri":
                    uri = Next(args, ref i);
                    break;
                case "--projection":
                    projection = Next(args, ref i);
                    break;
                case "--where":
                    where = Next(args, ref i);
                    break;
                case "--sort":
                    sort = Next(args, ref i);
                    break;
                case "--bind":
                    binds.Add(Next(args, ref i));
                    break;
                case "--user":
                    Next(args, ref i);
                    break;
                default:
                    if (!token.StartsWith("--", StringComparison.Ordinal) && uri is null)
                    {
                        uri = token;
                    }

                    break;
            }
        }

        if (uri is null)
        {
            throw new SimulatorError("Error: no URI specified");
        }

        var target = ResolveUri(uri);
        if (target is null)
        {
            throw new SimulatorError(
                $"Exception: java.lang.IllegalArgumentException: Unknown URL {uri}" +
                $"\nError while accessing provider:{ExtractAuthority(uri)}");
        }

        string? pathId = target.Value.PathId;
        var tableName = target.Value.Table;
        var implicitWhere = target.Value.ImplicitWhere;
        var effectiveWhere = CombineWhere(implicitWhere, where);

        return verb switch
        {
            "query" or "call" => Query(command, tableName, projection, effectiveWhere, sort, pathId),
            "insert" => Insert(command, tableName, binds, uri),
            "update" => Update(command, tableName, binds, effectiveWhere, pathId),
            "delete" => Delete(command, tableName, effectiveWhere, pathId),
            "read" => new ShellResult(command, string.Empty, 0),
            _ => throw new SimulatorError($"Error: unknown command {verb}")
        };
    }

    private static string Next(List<string> args, ref int index)
    {
        if (index + 1 >= args.Count)
        {
            throw new SimulatorError("Error: missing value for " + args[index]);
        }

        return args[++index];
    }

    private static string? CombineWhere(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first))
        {
            return second;
        }

        if (string.IsNullOrWhiteSpace(second))
        {
            return first;
        }

        return $"({first}) AND ({second})";
    }

    private ShellResult Query(string command, string tableName, string? projection, string? where, string? sort, string? pathId)
    {
        var table = _tables[tableName];

        var columns = projection is null
            ? table.Columns.ToList()
            : projection.Split(':', StringSplitOptions.RemoveEmptyEntries).ToList();

        var clause = WhereClause.Parse(CombineWhere(pathId is null ? null : "_id=" + pathId, where));
        var rows = table.Rows.Where(row => clause is null || clause.Matches(row)).ToList();

        if (!string.IsNullOrWhiteSpace(sort))
        {
            rows = ApplySort(rows, sort);
        }

        var sb = new StringBuilder();
        var index = 0;
        foreach (var row in rows)
        {
            sb.Append("Row: ").Append(index).Append(' ');
            for (var c = 0; c < columns.Count; c++)
            {
                if (c > 0)
                {
                    sb.Append(", ");
                }

                sb.Append(columns[c]).Append('=').Append(WhereClause.Format(GetValue(row, columns[c])));
            }

            sb.Append('\n');
            index++;
        }

        return new ShellResult(command, sb.ToString().TrimEnd('\n'), 0);
    }

    private List<SimRow> ApplySort(List<SimRow> rows, string sort)
    {
        IOrderedEnumerable<SimRow>? ordered = null;
        foreach (var part in sort.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var column = pieces[0];
            var descending = pieces.Length > 1 && pieces[1].Equals("DESC", StringComparison.OrdinalIgnoreCase);

            if (ordered is null)
            {
                ordered = descending
                    ? rows.OrderByDescending(row => GetValue(row, column) as IComparable, NullSafeComparer.Instance)
                    : rows.OrderBy(row => GetValue(row, column) as IComparable, NullSafeComparer.Instance);
            }
            else
            {
                ordered = descending
                    ? ordered.ThenByDescending(row => GetValue(row, column) as IComparable, NullSafeComparer.Instance)
                    : ordered.ThenBy(row => GetValue(row, column) as IComparable, NullSafeComparer.Instance);
            }
        }

        return ordered?.ToList() ?? rows;
    }

    private ShellResult Insert(string command, string tableName, List<string> binds, string uri)
    {
        var table = _tables[tableName];
        var values = ParseBinds(binds);

        if (tableName == "raw_contacts")
        {
            var id = NextId(table);
            var row = new SimRow(StringComparer.OrdinalIgnoreCase)
            {
                ["_id"] = id,
                ["contact_id"] = id,
                ["display_name"] = null,
                ["display_name_alt"] = null,
                ["account_name"] = values.GetValueOrDefault("account_name"),
                ["account_type"] = values.GetValueOrDefault("account_type"),
                ["deleted"] = 0L,
                ["starred"] = ToLong(values.GetValueOrDefault("starred")) ?? 0L,
                ["pinned"] = 0L,
                ["raw_contact_is_read_only"] = 0L,
                ["times_contacted"] = 0L,
                ["last_time_contacted"] = null,
                ["sort_key"] = null
            };

            table.Rows.Add(row);
            return new ShellResult(command,
                $"{ContactsContract.RawContactsUri}/{id.ToString(CultureInfo.InvariantCulture)}", 0);
        }

        if (tableName == "data")
        {
            var rawId = ToLong(values.GetValueOrDefault("raw_contact_id"));
            if (rawId is null)
            {
                throw new SimulatorError(
                    "Exception: java.lang.NullPointerException: Attempt to invoke virtual method on a null object " +
                    "reference (raw_contact_id is required)");
            }

            var rawTable = _tables["raw_contacts"];
            var owner = rawTable.Rows.FirstOrDefault(r => ToLong(r["_id"]) == rawId);
            if (owner is null)
            {
                throw new SimulatorError(
                    $"Exception: java.lang.IllegalArgumentException: raw contact {rawId} not found");
            }

            var mimetype = values.GetValueOrDefault("mimetype") as string;
            var mimetypeId = ToLong(values.GetValueOrDefault("mimetype_id"));
            if (mimetype is null && mimetypeId is not null)
            {
                mimetype = ContactsContract.MimetypeId.NameOf(mimetypeId.Value);
            }

            if (mimetype is null)
            {
                throw new SimulatorError("Exception: java.lang.IllegalArgumentException: mimetype required");
            }

            var id = NextId(table);
            var row = new SimRow(StringComparer.OrdinalIgnoreCase)
            {
                ["_id"] = id,
                ["raw_contact_id"] = rawId.Value,
                ["contact_id"] = owner["contact_id"],
                ["mimetype"] = mimetype,
                ["mimetype_id"] = ContactsContract.MimetypeId.FromMimetype(mimetype),
                ["data_version"] = 0L,
                ["is_primary"] = 0L,
                ["is_super_primary"] = 0L
            };

            for (var n = 1; n <= 15; n++)
            {
                row["data" + n.ToString(CultureInfo.InvariantCulture)] =
                    values.GetValueOrDefault("data" + n.ToString(CultureInfo.InvariantCulture));
            }

            table.Rows.Add(row);
            RefreshDisplayName(rawId.Value);

            return new ShellResult(command,
                $"{ContactsContract.DataUri}/{id.ToString(CultureInfo.InvariantCulture)}", 0);
        }

        // Other tables (calls, sms, bookmarks, events, groups) — a simple insert.
        var newId = NextId(table);
        var genericRow = new SimRow(StringComparer.OrdinalIgnoreCase) { ["_id"] = newId };

        // For calendar events the provider sets deleted=0 itself — the app filters on it.
        if (tableName == "events")
        {
            genericRow["deleted"] = 0L;
        }
        foreach (var pair in values)
        {
            genericRow[pair.Key] = pair.Value;
        }

        table.Rows.Add(genericRow);
        var baseUri = uri.Split('?')[0].TrimEnd('/');
        var uriNoId = System.Text.RegularExpressions.Regex.Replace(baseUri, @"/\d+$", string.Empty);
        return new ShellResult(command, uriNoId + "/" + newId.ToString(CultureInfo.InvariantCulture), 0);
    }

    private ShellResult Update(string command, string tableName, List<string> binds, string? where, string? pathId)
    {
        var table = _tables[tableName];
        var values = ParseBinds(binds);
        var clause = WhereClause.Parse(CombineWhere(pathId is null ? null : "_id=" + pathId, where));
        var targets = table.Rows.Where(row => clause is null || clause.Matches(row)).ToList();

        if (tableName == "raw_contacts" && ToLong(values.GetValueOrDefault("deleted")) == 1)
        {
            // The provider marks the contact as deleted — for the user it disappears together with the fields.
            foreach (var row in targets)
            {
                var id = ToLong(row["_id"]) ?? 0;
                _tables["data"].Rows.RemoveAll(d => ToLong(d["raw_contact_id"]) == id);
            }

            var removed = targets.Count;
            foreach (var row in targets)
            {
                table.Rows.Remove(row);
            }

            return new ShellResult(command, "Deleted: " + removed.ToString(CultureInfo.InvariantCulture), 0);
        }

        foreach (var row in targets)
        {
            foreach (var pair in values)
            {
                if (tableName == "data" && pair.Key.Equals("mimetype", StringComparison.OrdinalIgnoreCase) &&
                    pair.Value is string mimetype)
                {
                    row["mimetype_id"] = ContactsContract.MimetypeId.FromMimetype(mimetype);
                }

                row[pair.Key] = pair.Value;
            }
        }

        if (tableName == "data")
        {
            foreach (var rawId in targets.Select(row => ToLong(row["raw_contact_id"]) ?? 0).Distinct())
            {
                RefreshDisplayName(rawId);
            }
        }

        return new ShellResult(command, "Updated: " + targets.Count.ToString(CultureInfo.InvariantCulture), 0);
    }

    private ShellResult Delete(string command, string tableName, string? where, string? pathId)
    {
        var table = _tables[tableName];
        var clause = WhereClause.Parse(CombineWhere(pathId is null ? null : "_id=" + pathId, where));
        var targets = table.Rows.Where(row => clause is null || clause.Matches(row)).ToList();

        if (tableName == "raw_contacts")
        {
            foreach (var row in targets)
            {
                var id = ToLong(row["_id"]) ?? 0;
                _tables["data"].Rows.RemoveAll(d => ToLong(d["raw_contact_id"]) == id);
            }
        }

        if (tableName == "data")
        {
            var affectedRaw = targets.Select(row => ToLong(row["raw_contact_id"]) ?? 0).Distinct().ToList();
            foreach (var row in targets)
            {
                table.Rows.Remove(row);
            }

            foreach (var rawId in affectedRaw)
            {
                RefreshDisplayName(rawId);
            }
        }
        else
        {
            foreach (var row in targets)
            {
                table.Rows.Remove(row);
            }
        }

        return new ShellResult(command, "Deleted: " + targets.Count.ToString(CultureInfo.InvariantCulture), 0);
    }

    /// <summary>The provider recomputes the contact's display_name after the name row changes.</summary>
    private void RefreshDisplayName(long rawContactId)
    {
        var rawTable = _tables["raw_contacts"];
        var raw = rawTable.Rows.FirstOrDefault(r => ToLong(r["_id"]) == rawContactId);
        if (raw is null)
        {
            return;
        }

        var nameRow = _tables["data"].Rows.FirstOrDefault(d =>
            ToLong(d["raw_contact_id"]) == rawContactId && (d.GetValueOrDefault("mimetype") as string) ==
            ContactsContract.Mimetype.Name);

        if (nameRow is null)
        {
            // If there is no name, the provider substitutes the phone/e-mail/organization into display_name.
            var fallback = _tables["data"].Rows.FirstOrDefault(d =>
                ToLong(d["raw_contact_id"]) == rawContactId &&
                (d.GetValueOrDefault("mimetype") as string) is ContactsContract.Mimetype.Phone
                    or ContactsContract.Mimetype.Email or ContactsContract.Mimetype.Organization);

            raw["display_name"] = fallback?.GetValueOrDefault("data1") as string;
            raw["sort_key"] = raw["display_name"];
            return;
        }

        var display = nameRow.GetValueOrDefault("data4") as string;
        if (string.IsNullOrWhiteSpace(display))
        {
            display = string.Join(' ', new[]
            {
                nameRow.GetValueOrDefault("data1") as string,
                nameRow.GetValueOrDefault("data3") as string,
                nameRow.GetValueOrDefault("data2") as string
            }.Where(s => !string.IsNullOrWhiteSpace(s)));
        }

        raw["display_name"] = string.IsNullOrWhiteSpace(display) ? null : display;
        raw["sort_key"] = raw["display_name"];
    }

    private Dictionary<string, object?> ParseBinds(List<string> binds)
    {
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        foreach (var bind in binds)
        {
            // Format: column:type:value, where value may contain ':'
            var first = bind.IndexOf(':');
            if (first <= 0)
            {
                throw new SimulatorError($"Error: invalid bind argument '{bind}'");
            }

            var column = bind[..first];
            var rest = bind[(first + 1)..];
            var second = rest.IndexOf(':');
            var type = second < 0 ? rest : rest[..second];
            var rawValue = second < 0 ? string.Empty : rest[(second + 1)..];

            values[column] = type.ToLowerInvariant() switch
            {
                "null" => null,
                "s" => rawValue,
                "i" => long.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)
                    ? i
                    : throw new SimulatorError($"Error: bad integer value '{rawValue}'"),
                "l" => long.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)
                    ? l
                    : throw new SimulatorError($"Error: bad long value '{rawValue}'"),
                "f" or "d" => double.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                    ? d
                    : throw new SimulatorError($"Error: bad float value '{rawValue}'"),
                "b" => rawValue.Equals("true", StringComparison.OrdinalIgnoreCase) ? 1L : 0L,
                _ => throw new SimulatorError($"Error: unsupported bind type '{type}'")
            };
        }

        return values;
    }

    private static object? GetValue(SimRow row, string column) =>
        row.TryGetValue(column, out var value) ? value : null;

    private static long? ToLong(object? value) => value switch
    {
        long l => l,
        int i => i,
        string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
        bool b => b ? 1 : 0,
        _ => null
    };

    private static long NextId(SimTable table)
    {
        var max = 0L;
        foreach (var row in table.Rows)
        {
            var id = ToLong(row.GetValueOrDefault("_id")) ?? 0;
            if (id > max)
            {
                max = id;
            }
        }

        return max + 1;
    }

    private static string ExtractAuthority(string uri)
    {
        var withoutScheme = uri.StartsWith("content://", StringComparison.OrdinalIgnoreCase)
            ? uri[10..]
            : uri;

        var slash = withoutScheme.IndexOf('/');
        return slash < 0 ? withoutScheme : withoutScheme[..slash];
    }

    private (string Table, string? PathId, string? ImplicitWhere)? ResolveUri(string uri)
    {
        var trimmed = uri.Trim();
        if (!trimmed.StartsWith("content://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var body = trimmed[10..];
        var queryIndex = body.IndexOf('?');
        if (queryIndex >= 0)
        {
            body = body[..queryIndex];
        }

        body = body.TrimEnd('/');

        // Separate out the numeric row identifier.
        string? pathId = null;
        var segments = body.Split('/');
        if (segments.Length > 1 && long.TryParse(segments[^1], out var id))
        {
            pathId = id.ToString(CultureInfo.InvariantCulture);
            body = string.Join('/', segments[..^1]);
        }

        switch (body.ToLowerInvariant())
        {
            case "com.android.contacts/raw_contacts":
            case "com.android.contacts/raw_contacts/":
                return ("raw_contacts", pathId, null);

            case "com.android.contacts/data":
                return ("data", pathId, null);

            case "com.android.contacts/data/phones":
                return ("data", pathId, "mimetype='vnd.android.cursor.item/phone_v2'");

            case "com.android.contacts/data/emails":
                return ("data", pathId, "mimetype='vnd.android.cursor.item/email_v2'");

            case "com.android.contacts/data/postals":
                return ("data", pathId, "mimetype='vnd.android.cursor.item/postal-address_v2'");

            case "com.android.contacts/groups":
                return ("groups", pathId, null);

            case "com.android.contacts/contacts":
                return ("contacts", pathId, null);

            case "call_log/calls":
                return ("calls", pathId, null);

            case "sms":
            case "sms/inbox":
                return ("sms", pathId, body.EndsWith("inbox", StringComparison.OrdinalIgnoreCase) ? "type=1" : null);

            case "browser/bookmarks":
                return ("bookmarks", pathId, null);

            case "com.android.calendar/events":
                return ("events", pathId, null);

            case "com.android.calendar/calendars":
                return ("calendars", pathId, null);

            default:
                return null;
        }
    }

    // ---------------------------------------------------------------- schema --

    private void CreateSchema()
    {
        _tables["raw_contacts"] = new SimTable("raw_contacts",
            "_id", "contact_id", "display_name", "display_name_alt", "account_name", "account_type",
            "deleted", "starred", "pinned", "raw_contact_is_read_only", "times_contacted",
            "last_time_contacted", "sort_key");

        _tables["data"] = new SimTable("data",
            "_id", "raw_contact_id", "contact_id", "mimetype", "mimetype_id",
            "data1", "data2", "data3", "data4", "data5", "data6", "data7", "data8", "data9", "data10",
            "data11", "data12", "data13", "data14", "data15", "data_version", "is_primary", "is_super_primary");

        _tables["contacts"] = new SimTable("contacts",
            "_id", "display_name", "starred", "has_phone_number", "contact_last_updated_timestamp");

        _tables["groups"] = new SimTable("groups",
            "_id", "title", "notes", "account_name", "account_type", "group_visible", "system_group", "deleted");

        _tables["calls"] = new SimTable("calls",
            "_id", "number", "name", "cached_name", "type", "date", "duration", "new", "countryiso");

        _tables["sms"] = new SimTable("sms",
            "_id", "address", "body", "type", "date", "read", "thread_id", "person");

        _tables["bookmarks"] = new SimTable("bookmarks",
            "_id", "title", "url", "created", "visits", "bookmark");

        _tables["calendars"] = new SimTable("calendars",
            "_id", "calendar_displayName", "account_name", "account_type", "calendar_color",
            "calendar_access_level", "visible", "sync_events");

        _tables["events"] = new SimTable("events",
            "_id", "calendar_id", "title", "description", "eventLocation", "dtstart", "dtend", "allDay",
            "eventTimezone", "hasAlarm", "deleted");

        foreach (var (key, value) in BuildProperties())
        {
            _props[key] = value;
        }
    }

    private static Dictionary<string, string> BuildProperties() => new(StringComparer.Ordinal)
    {
        ["ro.product.manufacturer"] = "Google",
        ["ro.product.model"] = "Pixel 8",
        ["ro.product.name"] = "shiba",
        ["ro.build.version.release"] = "14",
        ["ro.build.version.sdk"] = "34",
        ["ro.build.id"] = "UQ1A.240205.004",
        ["ro.build.fingerprint"] = "google/shiba/shiba:14/UQ1A.240205.004/11269751:user/release-keys",
        ["ro.product.cpu.abi"] = "arm64-v8a",
        ["ro.serialno"] = "DEMO0001",
        ["persist.sys.locale"] = "ru-RU",
        ["gsm.sim.operator.alpha"] = "MTS RUS",
        ["gsm.operator.alpha"] = "MTS"
    };

    // ------------------------------------------------------------- demo data --

    private void SeedData()
    {
        var accounts = new[]
        {
            new { Name = (string?)null, Type = (string?)null },
            new { Name = (string?)null, Type = (string?)null },
            new { Name = (string?)null, Type = (string?)null },
            new { Name = (string?)null, Type = (string?)null }
        };

        AddContact("Иван", "Петров", accountName: null, accountType: null,
            phones: new[] { ("+7 916 123-45-67", ContactsContract.PhoneType.Mobile), ("+7 495 123-45-67", ContactsContract.PhoneType.Work) },
            email: "i.petrov@example.ru",
            organization: "ООО «Ромашка»", title: "Директор",
            note: "Друг детства", birthday: "1985-04-12", group: "Друзья",
            address: ("ул. Колчака, 12", "Санкт-Петербург", "Санкт-Петербург", "190000", "Россия"));

        AddContact("Мария", "Сидорова", null, null,
            phones: new[] { ("+7 903 987-65-43", ContactsContract.PhoneType.Mobile) },
            email: "m.sidorova@example.com",
            organization: "Институт физики", title: "Научный сотрудник",
            note: "Коллега, встреча в среду", birthday: "1990-11-03", group: "Работа");

        AddContact("Алексей", "Кузнецов", null, null,
            phones: new[] { ("+7 921 555-11-22", ContactsContract.PhoneType.Mobile), ("+7 812 333-44-55", ContactsContract.PhoneType.Home) },
            email: "alex@kuznetsov.ru",
            organization: "Кузнецов и Партнёры", title: "Юрист",
            note: "Договор аренды", birthday: "1978-02-27", group: "Работа",
            address: ("Невский пр., 88", "Санкт-Петербург", "Ленинградская обл.", "191025", "Россия"));

        AddContact("Ольга", "Смирнова", null, null,
            phones: new[] { ("+7 926 222-33-44", ContactsContract.PhoneType.Mobile) },
            email: "olga.smirnova@mail.ru",
            organization: "Школа №1234", title: "Учитель",
            birthday: "1982-06-15", group: "Семья");

        AddContact("Дмитрий", "Волков", null, null,
            phones: new[] { ("+7 915 444-55-66", ContactsContract.PhoneType.Mobile), ("+7 495 777-88-99", ContactsContract.PhoneType.Work) },
            email: "d.volkov@corp.example", organization: "Яндекс", title: "Разработчик",
            note: "Тимлид проекта", birthday: "1993-08-21", group: "Работа");

        AddContact("Анна", "Морозова", null, null,
            phones: new[] { ("+7 903 111-22-33", ContactsContract.PhoneType.Mobile) },
            email: "anna.morozova@example.org", organization: "Клиника «Здоровье»",
            title: "Врач-кардиолог", birthday: "1988-12-05", group: "Семья",
            address: ("ул. Гагарина, 4, кв. 15", "Казань", "Татарстан", "420111", "Россия"));

        AddContact("Сергей", "Новиков", null, null,
            phones: new[] { ("+7 917 999-88-77", ContactsContract.PhoneType.Mobile) },
            email: "s.novikov@example.ru", organization: "Автосервис «Мотор»",
            title: "Механик", note: "Запчасти на заказ", group: "Друзья");

        AddContact("Елена", "Фёдорова", null, null,
            phones: new[] { ("+7 909 333-22-11", ContactsContract.PhoneType.Mobile) },
            email: "e.fedorova@example.net", organization: "Дизайн-студия «Пиксель»",
            title: "Арт-директор", birthday: "1991-03-30", group: "Работа");

        AddContact("Николай", "Максимов", null, null,
            phones: new[] { ("+7 962 777-66-55", ContactsContract.PhoneType.Mobile), ("+7 495 222-11-00", ContactsContract.PhoneType.Work) },
            email: "n.maximov@example.ru", organization: "СтройИнвест", title: "Прораб",
            group: "Работа");

        AddContact("Татьяна", "Белова", null, null,
            phones: new[] { ("+7 985 444-77-88", ContactsContract.PhoneType.Mobile) },
            email: "t.belova@example.ru", organization: "Библиотека им. Пушкина",
            title: "Библиотекарь", birthday: "1975-09-18", group: "Друзья");

        AddContact("Павел", "Григорьев", null, null,
            phones: new[] { ("+7 903 555-66-77", ContactsContract.PhoneType.Mobile) },
            email: "p.grigoriev@example.ru", organization: "Фриланс", title: "Фотограф",
            note: "Съёмка свадьбы 12 июня", birthday: "1987-07-07", group: "Друзья");

        AddContact("Ирина", "Соколова", null, null,
            phones: new[] { ("+7 916 888-99-00", ContactsContract.PhoneType.Mobile), ("+7 495 444-55-66", ContactsContract.PhoneType.Home) },
            email: "i.sokolova@example.com", organization: "Банк «Прогресс»",
            title: "Менеджер", birthday: "1994-01-25", group: "Работа");

        AddContact("Артём", "Лебедев", null, null,
            phones: new[] { ("+7 926 123-99-88", ContactsContract.PhoneType.Mobile) },
            email: "a.lebedev@example.ru", group: "Друзья");

        AddContact("Наталья", "Козлова", null, null,
            phones: new[] { ("+7 905 777-11-22", ContactsContract.PhoneType.Mobile) },
            email: "n.kozlova@example.ru", organization: "Детский сад «Солнышко»",
            title: "Воспитатель", birthday: "1983-05-11", group: "Семья");

        AddContact("Виктор", "Егоров", null, null,
            phones: new[] { ("+7 921 333-55-77", ContactsContract.PhoneType.Mobile) },
            email: "v.egorov@example.ru", organization: "Северный порт", title: "Логист",
            group: "Работа");

        AddContact("Юлия", "Павлова", null, null,
            phones: new[] { ("+7 999 010-20-30", ContactsContract.PhoneType.Mobile) },
            email: "y.pavlova@example.com", organization: "Маркетинг-агентство",
            title: "Копирайтер", birthday: "1996-10-02", group: "Работа");

        AddContact("Роман", "Дмитриев", null, null,
            phones: new[] { ("+7 916 555-55-55", ContactsContract.PhoneType.Mobile) },
            email: "r.dmitriev@example.ru", organization: "IT-поддержка",
            title: "Системный администратор", note: "Настройка VPN", group: "Работа");

        AddContact("Светлана", "Никитина", null, null,
            phones: new[] { ("+7 903 646-46-46", ContactsContract.PhoneType.Mobile) },
            email: "s.nikitina@example.ru", organization: "Ресторан «Ветер»",
            title: "Администратор", birthday: "1989-08-08", group: "Друзья");

        AddContact("Максим", "Орлов", null, null,
            phones: new[] { ("+7 917 202-20-20", ContactsContract.PhoneType.Mobile) },
            email: "m.orlov@example.ru", organization: "Автошкола «Драйв»",
            title: "Инструктор", group: "Друзья",
            address: ("пр. Мира, 101", "Екатеринбург", "Свердловская обл.", "620000", "Россия"));

        AddContact("Анастасия", "Зайцева", null, null,
            phones: new[] { ("+7 962 404-40-40", ContactsContract.PhoneType.Mobile) },
            email: "a.zaitseva@example.com", organization: "Стоматология «Улыбка»",
            title: "Стоматолог", birthday: "1992-04-19", group: "Семья");

        AddContact("Григорий", "Титов", null, null,
            phones: new[] { ("+7 985 101-01-01", ContactsContract.PhoneType.Mobile) },
            email: "g.titov@example.ru", organization: "Издательство «Слово»",
            title: "Редактор", group: "Работа");

        AddContact("Вера", "Комарова", null, null,
            phones: new[] { ("+7 905 303-30-30", ContactsContract.PhoneType.Mobile) },
            email: "v.komarova@example.ru", birthday: "1971-02-14", group: "Семья",
            note: "День рождения — 14 февраля");

        AddContact("Денис", "Беляев", null, null,
            phones: new[] { ("+7 926 505-50-50", ContactsContract.PhoneType.Mobile) },
            email: "d.belyaev@example.ru", organization: "Спортклуб «Атлет»",
            title: "Тренер", group: "Друзья");

        AddContact("Ксения", "Родионова", null, null,
            phones: new[] { ("+7 903 707-70-70", ContactsContract.PhoneType.Mobile) },
            email: "k.rodionova@example.com", organization: "Турагентство «Полёт»",
            title: "Менеджер по туризму", birthday: "1995-06-23", group: "Работа");

        AddContact("Фёдор", "Соловьёв", null, null,
            phones: new[] { ("+7 916 909-09-09", ContactsContract.PhoneType.Mobile) },
            email: "f.soloviev@example.ru", organization: "Фермерское хозяйство",
            title: "Агроном", group: "Друзья", note: "Поставки овощей");

        AddContact("Людмила", "Ершова", null, null,
            phones: new[] { ("+7 917 121-21-21", ContactsContract.PhoneType.Mobile) },
            email: "l.ershova@example.ru", organization: "Дом культуры",
            title: "Художественный руководитель", birthday: "1969-12-31", group: "Семья");

        // Contacts of third-party apps: hidden by default, as in MyPhoneExplorer.
        AddContact("Анна", "Телеграм", accountName: "234369994", accountType: "org.telegram.messenger",
            phones: new[] { ("+7 900 000-00-77", ContactsContract.PhoneType.Mobile) },
            organization: "Telegram", note: "Профиль Telegram");
        AddContact("Пётр", "Вайбер", accountName: "+79516831996", accountType: "com.viber.voip",
            phones: new[] { ("+7 900 000-00-88", ContactsContract.PhoneType.Mobile) },
            organization: "Viber");

        SeedPhoto(1);   // Иван Петров
        SeedPhoto(3);   // Алексей Кузнецов
        SeedCalendars();
        SeedFileSystem();
        SeedGroups();
        SeedCallLog();
        SeedMessages();
        SeedBookmarks();
        SeedEvents();
    }

    /// <summary>Photo for the demo: a small PNG stored in data15.</summary>
    private static readonly byte[] DemoPhoto = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAJUlEQVR4nGP8//8/AyWAiYFCMLwVMDIwMDAw/v//H28ImBgYGBgA5IcD/9EvJikAAAAASUVORK5CYII=");

    private void SeedGroups()
    {
        var groups = _tables["groups"];
        groups.Rows.Add(new SimRow(StringComparer.OrdinalIgnoreCase)
        {
            ["_id"] = 1L, ["title"] = "Семья", ["notes"] = "Родственники",
            ["account_name"] = null, ["account_type"] = null,
            ["group_visible"] = 1L, ["system_group"] = 0L, ["deleted"] = 0L
        });
        groups.Rows.Add(new SimRow(StringComparer.OrdinalIgnoreCase)
        {
            ["_id"] = 2L, ["title"] = "Работа", ["notes"] = "Коллеги и партнёры",
            ["account_name"] = null, ["account_type"] = null,
            ["group_visible"] = 1L, ["system_group"] = 0L, ["deleted"] = 0L
        });
        groups.Rows.Add(new SimRow(StringComparer.OrdinalIgnoreCase)
        {
            ["_id"] = 3L, ["title"] = "Друзья", ["notes"] = null,
            ["account_name"] = null, ["account_type"] = null,
            ["group_visible"] = 1L, ["system_group"] = 0L, ["deleted"] = 0L
        });
        groups.Rows.Add(new SimRow(StringComparer.OrdinalIgnoreCase)
        {
            ["_id"] = 4L, ["title"] = "VIP", ["notes"] = null,
            ["account_name"] = null, ["account_type"] = null,
            ["group_visible"] = 1L, ["system_group"] = 0L, ["deleted"] = 0L
        });
    }

    /// <summary>Adds a mimetype=photo row with a BLOB in data15.</summary>
    private void SeedPhoto(long rawContactId)
    {
        DataRow(_tables["data"], rawContactId, ContactsContract.Mimetype.Photo,
            ContactsContract.MimetypeId.Photo, new() { ["data15"] = DemoPhoto });
    }

    /// <summary>Demo files on the «phone» — for the file browser.</summary>
    private void SeedFileSystem()
    {
        var files = new (string Path, string Content)[]
        {
            ("/sdcard/Download/notes.txt", "Заметки из демо-режима ADB Phone Explorer"),
            ("/sdcard/Download/contacts-backup.vcf", "BEGIN:VCARD\r\nVERSION:3.0\r\nFN:Demo\r\nEND:VCARD\r\n"),
            ("/sdcard/DCIM/Camera/photo-001.jpg", "demo image content"),
            ("/sdcard/Music/track.mp3", "demo audio content"),
            ("/sdcard/Documents/report.csv", "Name;Phone\r\nDemo;+7 900 000-00-00\r\n")
        };

        foreach (var (path, content) in files)
        {
            var full = DevicePath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        Directory.CreateDirectory(DevicePath("/sdcard/Pictures"));
        Directory.CreateDirectory(DevicePath("/sdcard/Android/data"));
    }

    /// <summary>Calendars available for writing events.</summary>
    private void SeedCalendars()
    {
        var calendars = new SimRow(StringComparer.OrdinalIgnoreCase)
        {
            ["_id"] = 1L,
            ["calendar_displayName"] = "Локальный календарь",
            ["account_name"] = null,
            ["account_type"] = null,
            ["calendar_color"] = "#3F51B5",
            ["calendar_access_level"] = 700L,
            ["visible"] = 1L,
            ["sync_events"] = 1L
        };

        _tables["calendars"].Rows.Add(calendars);
    }

    private void AddContact(
        string firstName,
        string lastName,
        string? accountName,
        string? accountType,
        (string Number, int Type)[]? phones = null,
        string? email = null,
        string? organization = null,
        string? title = null,
        string? note = null,
        string? birthday = null,
        string? group = null,
        (string Street, string City, string Region, string PostCode, string Country)? address = null,
        string? website = null)
    {
        var raw = _tables["raw_contacts"];
        var data = _tables["data"];
        var rawId = NextId(raw);
        var displayName = (firstName + " " + lastName).Trim();

        var rawRow = new SimRow(StringComparer.OrdinalIgnoreCase)
        {
            ["_id"] = rawId,
            ["contact_id"] = rawId,
            ["display_name"] = displayName,
            ["display_name_alt"] = lastName + " " + firstName,
            ["account_name"] = accountName,
            ["account_type"] = accountType,
            ["deleted"] = 0L,
            ["starred"] = group == "Семья" ? 1L : 0L,
            ["pinned"] = 0L,
            ["raw_contact_is_read_only"] = 0L,
            ["times_contacted"] = 0L,
            ["last_time_contacted"] = null,
            ["sort_key"] = displayName
        };

        raw.Rows.Add(rawRow);

        DataRow(data, rawId, ContactsContract.Mimetype.Name, ContactsContract.MimetypeId.Name, new()
        {
            ["data1"] = firstName,
            ["data2"] = lastName,
            ["data3"] = string.Empty,
            ["data4"] = displayName
        });

        if (phones is not null)
        {
            foreach (var (number, type) in phones)
            {
                DataRow(data, rawId, ContactsContract.Mimetype.Phone, ContactsContract.MimetypeId.Phone, new()
                {
                    ["data1"] = number,
                    ["data2"] = (long)type,
                    ["data3"] = string.Empty,
                    ["data4"] = Sn.Normalize(number)
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            DataRow(data, rawId, ContactsContract.Mimetype.Email, ContactsContract.MimetypeId.Email, new()
            {
                ["data1"] = email,
                ["data2"] = 1L
            });

            DataRow(data, rawId, ContactsContract.Mimetype.Email, ContactsContract.MimetypeId.Email, new()
            {
                ["data1"] = email!.Split('@')[0] + "@gmail.com",
                ["data2"] = 2L
            });
        }

        if (!string.IsNullOrWhiteSpace(organization))
        {
            DataRow(data, rawId, ContactsContract.Mimetype.Organization, ContactsContract.MimetypeId.Organization, new()
            {
                ["data1"] = organization,
                ["data4"] = title ?? string.Empty
            });
        }

        if (!string.IsNullOrWhiteSpace(website))
        {
            DataRow(data, rawId, ContactsContract.Mimetype.Website, ContactsContract.MimetypeId.Website, new()
            {
                ["data1"] = website,
                ["data2"] = 1L
            });
        }

        if (!string.IsNullOrWhiteSpace(birthday))
        {
            DataRow(data, rawId, ContactsContract.Mimetype.Event, ContactsContract.MimetypeId.Event, new()
            {
                ["data1"] = birthday,
                ["data2"] = (long)ContactsContract.EventType.Birthday
            });
        }

        if (!string.IsNullOrWhiteSpace(note))
        {
            DataRow(data, rawId, ContactsContract.Mimetype.Note, ContactsContract.MimetypeId.Note, new()
            {
                ["data1"] = note
            });
        }

        if (address is not null)
        {
            DataRow(data, rawId, ContactsContract.Mimetype.Postal, ContactsContract.MimetypeId.Postal, new()
            {
                ["data1"] = $"{address.Value.Street}, {address.Value.City}, {address.Value.PostCode}, {address.Value.Country}",
                ["data2"] = 1L,
                ["data4"] = address.Value.Street,
                ["data7"] = address.Value.City,
                ["data8"] = address.Value.Region,
                ["data9"] = address.Value.PostCode,
                ["data10"] = address.Value.Country
            });
        }

        if (!string.IsNullOrWhiteSpace(group))
        {
            var groupId = group switch
            {
                "Семья" => 1L,
                "Работа" => 2L,
                "Друзья" => 3L,
                _ => 4L
            };

            DataRow(data, rawId, ContactsContract.Mimetype.GroupMembership,
                ContactsContract.MimetypeId.GroupMembership, new() { ["data1"] = groupId });
        }

        var contacts = _tables["contacts"];
        contacts.Rows.Add(new SimRow(StringComparer.OrdinalIgnoreCase)
        {
            ["_id"] = rawId,
            ["display_name"] = displayName,
            ["starred"] = 0L,
            ["has_phone_number"] = phones is { Length: > 0 } ? 1L : 0L,
            ["contact_last_updated_timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });
    }

    private void DataRow(
        SimTable data,
        long rawContactId,
        string mimetype,
        long mimetypeId,
        Dictionary<string, object?> values)
    {
        var row = new SimRow(StringComparer.OrdinalIgnoreCase)
        {
            ["_id"] = NextId(data),
            ["raw_contact_id"] = rawContactId,
            ["contact_id"] = rawContactId,
            ["mimetype"] = mimetype,
            ["mimetype_id"] = mimetypeId,
            ["data_version"] = 0L,
            ["is_primary"] = 0L,
            ["is_super_primary"] = 0L
        };

        for (var n = 1; n <= 15; n++)
        {
            row["data" + n.ToString(CultureInfo.InvariantCulture)] = null;
        }

        foreach (var pair in values)
        {
            row[pair.Key] = pair.Value;
        }

        data.Rows.Add(row);
    }

    private void SeedCallLog()
    {
        var calls = _tables["calls"];
        var now = DateTimeOffset.Now;
        var entries = new (string Number, string Name, int Type, int MinutesAgo, int Duration)[]
        {
            ("+7 916 123-45-67", "Иван Петров", 1, 12, 245),
            ("+7 903 987-65-43", "Мария Сидорова", 3, 55, 0),
            ("+7 921 555-11-22", "Алексей Кузнецов", 2, 130, 610),
            ("+7 926 222-33-44", "Ольга Смирнова", 1, 190, 87),
            ("+7 915 444-55-66", "Дмитрий Волков", 3, 260, 0),
            ("+7 903 111-22-33", "Анна Морозова", 2, 300, 320),
            ("+7 917 999-88-77", "Сергей Новиков", 1, 420, 154),
            ("+7 909 333-22-11", "Елена Фёдорова", 3, 500, 0),
            ("+7 962 777-66-55", "Николай Максимов", 2, 640, 90),
            ("+7 985 444-77-88", "Татьяна Белова", 1, 700, 210),
            ("+7 916 888-99-00", "Ирина Соколова", 2, 820, 45),
            ("+7 926 123-99-88", "Артём Лебедев", 3, 900, 0),
            ("+7 905 777-11-22", "Наталья Козлова", 1, 1010, 380),
            ("+7 999 010-20-30", "Юлия Павлова", 2, 1180, 120),
            ("+7 916 555-55-55", "Роман Дмитриев", 1, 1300, 60),
            ("+7 903 646-46-46", "Светлана Никитина", 3, 1440, 0),
            ("+7 917 202-20-20", "Максим Орлов", 2, 1500, 275),
            ("+7 962 404-40-40", "Анастасия Зайцева", 1, 1620, 130),
            ("+7 985 101-01-01", "Григорий Титов", 2, 1780, 95),
            ("+7 905 303-30-30", "Вера Комарова", 3, 1900, 0)
        };

        long id = 1;
        foreach (var entry in entries)
        {
            calls.Rows.Add(new SimRow(StringComparer.OrdinalIgnoreCase)
            {
                ["_id"] = id++,
                ["number"] = entry.Number,
                ["name"] = entry.Name,
                ["cached_name"] = entry.Name,
                ["type"] = (long)entry.Type,
                ["date"] = now.AddMinutes(-entry.MinutesAgo).ToUnixTimeMilliseconds(),
                ["duration"] = (long)entry.Duration,
                ["new"] = entry.Type == 3 ? 1L : 0L,
                ["countryiso"] = "RU"
            });
        }
    }

    private void SeedMessages()
    {
        var sms = _tables["sms"];
        var now = DateTimeOffset.Now;
        var entries = new (string Address, string Body, int Type, int MinutesAgo)[]
        {
            ("+7 916 123-45-67", "Привет! Встречаемся в 18:00 у метро.", 1, 25),
            ("+7 903 987-65-43", "Спасибо, всё получилось!", 2, 40),
            ("MTS", "Баланс: 540 руб. Пополните счёт до 1 числа.", 1, 95),
            ("+7 921 555-11-22", "Документы отправил на почту.", 1, 140),
            ("+7 926 222-33-44", "Хорошо, договорились.", 2, 200),
            ("+7 915 444-55-66", "Напоминание: созвон в 10:00.", 1, 260),
            ("+7 903 111-22-33", "Я на месте, жду тебя у входа.", 1, 320),
            ("+7 917 999-88-77", "Ключи оставил у консьержа.", 1, 400),
            ("+7 909 333-22-11", "Макеты готовы, посмотри пожалуйста.", 2, 460),
            ("+7 926 123-99-88", "Кино в субботу? 🍿", 1, 520),
            ("+7 905 777-11-22", "Мама, я приеду в воскресенье.", 2, 610),
            ("+7 999 010-20-30", "Текст опубликован, проверь ленту.", 1, 700),
            ("+7 916 555-55-55", "Пароль от Wi-Fi: router12345", 1, 800),
            ("+7 903 646-46-46", "Столик на 20:00 подтверждён.", 2, 880),
            ("+7 917 202-20-20", "Завтра в 9:00 практический экзамен.", 1, 960)
        };

        long id = 1;
        foreach (var entry in entries)
        {
            sms.Rows.Add(new SimRow(StringComparer.OrdinalIgnoreCase)
            {
                ["_id"] = id,
                ["address"] = entry.Address,
                ["body"] = entry.Body,
                ["type"] = (long)entry.Type,
                ["date"] = now.AddMinutes(-entry.MinutesAgo).ToUnixTimeMilliseconds(),
                ["read"] = 1L,
                ["thread_id"] = id,
                ["person"] = null
            });
            id++;
        }
    }

    private void SeedBookmarks()
    {
        var bookmarks = _tables["bookmarks"];
        var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        var entries = new (string Title, string Url)[]
        {
            ("Linux Mint", "https://linuxmint.com"),
            ("GitHub", "https://github.com"),
            ("Avalonia UI", "https://avaloniaui.net"),
            ("Документация Android", "https://developer.android.com"),
            ("NuGet", "https://nuget.org"),
            ("Хабр", "https://habr.com"),
            ("Погода", "https://yandex.ru/pogoda")
        };

        long id = 1;
        foreach (var entry in entries)
        {
            bookmarks.Rows.Add(new SimRow(StringComparer.OrdinalIgnoreCase)
            {
                ["_id"] = id,
                ["title"] = entry.Title,
                ["url"] = entry.Url,
                ["created"] = now,
                ["visits"] = id,
                ["bookmark"] = 1L
            });
            id++;
        }
    }

    private void SeedEvents()
    {
        var events = _tables["events"];
        var start = new DateTimeOffset(DateTime.Today.AddDays(1).AddHours(10));
        var entries = new (string Title, string Place, int DayOffset, int Hour, int LengthHours)[]
        {
            ("Созвон с командой", "Онлайн", 0, 10, 1),
            ("Планирование спринта", "Офис, 3 этаж", 1, 14, 2),
            ("День рождения Ивана", "Кафе «Лето»", 3, 18, 3),
            ("Стоматолог", "Клиника «Улыбка»", 5, 9, 1),
            ("Отпуск", "Сочи", 12, 8, 168)
        };

        long id = 1;
        foreach (var entry in entries)
        {
            var startTime = new DateTimeOffset(DateTime.Today.AddDays(entry.DayOffset).AddHours(entry.Hour));
            events.Rows.Add(new SimRow(StringComparer.OrdinalIgnoreCase)
            {
                ["_id"] = id,
                ["calendar_id"] = 1L,
                ["title"] = entry.Title,
                ["description"] = string.Empty,
                ["eventLocation"] = entry.Place,
                ["dtstart"] = startTime.ToUnixTimeMilliseconds(),
                ["dtend"] = startTime.AddHours(entry.LengthHours).ToUnixTimeMilliseconds(),
                ["allDay"] = entry.LengthHours >= 24 ? 1L : 0L,
                ["eventTimezone"] = "Europe/Moscow",
                ["hasAlarm"] = 0L,
                ["deleted"] = 0L
            });
            id++;
        }

        _ = start;
    }
}

/// <summary>Error inside the simulator — turned into text the way the Android provider would return it.</summary>
internal sealed class SimulatorError : Exception
{
    public SimulatorError(string message)
        : base(message)
    {
    }
}

/// <summary>Simulator table row.</summary>
public sealed class SimRow : Dictionary<string, object?>
{
    public SimRow(IEqualityComparer<string> comparer)
        : base(comparer)
    {
    }
}

/// <summary>Simulator table.</summary>
public sealed class SimTable
{
    public SimTable(string name, params string[] columns)
    {
        Name = name;
        Columns = columns;
    }

    public string Name { get; }

    public IReadOnlyList<string> Columns { get; }

    public List<SimRow> Rows { get; } = new();
}

/// <summary>Value comparison that accounts for null (null goes last on ASC).</summary>
internal sealed class NullSafeComparer : IComparer<IComparable?>
{
    public static readonly NullSafeComparer Instance = new();

    public int Compare(IComparable? x, IComparable? y)
    {
        if (x is null && y is null)
        {
            return 0;
        }

        if (x is null)
        {
            return 1;
        }

        if (y is null)
        {
            return -1;
        }

        if (x is string left && y is string right)
        {
            return string.Compare(left, right, StringComparison.CurrentCultureIgnoreCase);
        }

        return x.CompareTo(y);
    }
}

/// <summary>Normalization helper functions.</summary>
internal static class Sn
{
    public static string Normalize(string? number)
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
}
