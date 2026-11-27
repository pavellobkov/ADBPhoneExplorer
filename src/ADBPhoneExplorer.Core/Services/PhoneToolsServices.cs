using System.Globalization;
using System.Text.RegularExpressions;
using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Models;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>Результат автоматической отправки SMS.</summary>
public sealed class SmsSendResult
{
    public bool Sent { get; init; }

    public bool DryRun { get; init; }

    public int? ButtonX { get; init; }

    public int? ButtonY { get; init; }

    public string? Error { get; init; }

    public static SmsSendResult Failure(string error) => new() { Error = error };
}

/// <summary>
/// Отправка SMS «сразу», без ручного нажатия «Отправить» на телефоне.
/// </summary>
/// <remarks>
/// Android не позволяет отправить SMS через <c>am</c>/<c>content</c> без приложения с
/// разрешением SEND_SMS. Поэтому используется автоматизация интерфейса телефона:
/// <list type="number">
/// <item>открываем штатное окно сообщения с заполненным номером и текстом (intent SENDTO);</item>
/// <item>через <c>uiautomator dump</c> находим кнопку «Отправить» и её координаты;</item>
/// <item>нажимаем её через <c>input tap</c>;</item>
/// <item>проверяем результат в <c>content://sms</c> (появилось исходящее сообщение с нашим текстом).</item>
/// </list>
/// Есть режим <c>dryRun</c>: находит кнопку и возвращает её координаты, ничего не отправляя.
/// </remarks>
public sealed class SmsSendService : ContentRepository
{
    private const string UiDumpPath = "/sdcard/mpe_ui.xml";

    private static readonly string[] SendButtonLabels =
    {
        "send", "отправить", "senden", "αποστολή", "envoyer", "enviar", "invia", "выслать"
    };

    public SmsSendService(IDeviceTransport transport)
        : base(transport)
    {
    }

    /// <summary>Открывает композер с текстом и (если не dryRun) нажимает «Отправить».</summary>
    public async Task<SmsSendResult> SendAsync(
        string number,
        string text,
        bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(number))
        {
            return SmsSendResult.Failure(Loc.T("Укажите номер телефона."));
        }

        try
        {
            // 1. Открываем окно сообщения с заполненным текстом.
            var open = "am start -a android.intent.action.SENDTO -d " + ShellQuote.QuoteIfNeeded("sms:" + number) +
                       " --es sms_body " + ShellQuote.QuoteIfNeeded(text ?? string.Empty) +
                       " --ez exit_on_sent true";
            var opened = await RunAsync(open, cancellationToken).ConfigureAwait(false);
            if (!opened.Success && !opened.Output.Contains("Starting", StringComparison.OrdinalIgnoreCase))
            {
                return SmsSendResult.Failure(Loc.T("Не удалось открыть приложение сообщений: {0}", opened.Output.Trim()));
            }

            // 2. Даём приложению время отрисовать окно и вставить текст.
            await Task.Delay(TimeSpan.FromSeconds(2.5), cancellationToken).ConfigureAwait(false);

            // 3. Снимаем разметку интерфейса и ищем кнопку отправки.
            var button = await FindSendButtonAsync(cancellationToken).ConfigureAwait(false);
            if (button is null)
            {
                await CloseComposerAsync(cancellationToken).ConfigureAwait(false);
                return SmsSendResult.Failure(
                    Loc.T("Не нашёл кнопку «Отправить» в приложении сообщений на телефоне."));
            }

            if (dryRun)
            {
                await CloseComposerAsync(cancellationToken).ConfigureAwait(false);
                return new SmsSendResult { DryRun = true, ButtonX = button.Value.X, ButtonY = button.Value.Y };
            }

            // 4. Нажимаем кнопку отправки.
            await RunAsync(
                string.Create(CultureInfo.InvariantCulture, $"input tap {button.Value.X} {button.Value.Y}"),
                cancellationToken).ConfigureAwait(false);

            // 5. Проверяем, что сообщение действительно ушло.
            var sent = await WaitForSentAsync(number, text ?? string.Empty, cancellationToken).ConfigureAwait(false);
            if (!sent)
            {
                // Возможен диалог выбора SIM — пробуем подтвердить первый вариант.
                var confirmed = await ConfirmSimDialogAsync(cancellationToken).ConfigureAwait(false);
                if (confirmed)
                {
                    sent = await WaitForSentAsync(number, text ?? string.Empty, cancellationToken).ConfigureAwait(false);
                }
            }

            await CloseComposerAsync(cancellationToken).ConfigureAwait(false);

            return sent
                ? new SmsSendResult { Sent = true, ButtonX = button.Value.X, ButtonY = button.Value.Y }
                : SmsSendResult.Failure(Loc.T("Сообщение не появилось в списке отправленных — проверьте телефон."));
        }
        catch (Exception ex)
        {
            return SmsSendResult.Failure(ex.Message);
        }
    }

    /// <summary>Безопасная проверка: находит кнопку «Отправить», ничего не нажимая.</summary>
    public async Task<SmsSendResult> ProbeAsync(string number, CancellationToken cancellationToken = default)
    {
        var open = "am start -a android.intent.action.SENDTO -d " + ShellQuote.QuoteIfNeeded("sms:" + number) +
                   " --es sms_body " + ShellQuote.QuoteIfNeeded("probe") + " --ez exit_on_sent true";
        await RunAsync(open, cancellationToken).ConfigureAwait(false);
        await Task.Delay(TimeSpan.FromSeconds(2.5), cancellationToken).ConfigureAwait(false);
        var button = await FindSendButtonAsync(cancellationToken).ConfigureAwait(false);
        await CloseComposerAsync(cancellationToken).ConfigureAwait(false);

        return button is null
            ? SmsSendResult.Failure(Loc.T("Не нашёл кнопку «Отправить» в приложении сообщений на телефоне."))
            : new SmsSendResult { DryRun = true, ButtonX = button.Value.X, ButtonY = button.Value.Y };
    }

    private async Task<(int X, int Y)?> FindSendButtonAsync(CancellationToken cancellationToken)
    {
        var dump = await RunAsync("uiautomator dump " + UiDumpPath, cancellationToken).ConfigureAwait(false);
        if (!dump.Success && !dump.Output.Contains("dumped", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var localPath = Path.Combine(Path.GetTempPath(), "mpe_ui_" + Guid.NewGuid().ToString("N") + ".xml");

        try
        {
            await Transport.PullFileAsync(UiDumpPath, localPath, cancellationToken).ConfigureAwait(false);
            var xml = await File.ReadAllTextAsync(localPath, cancellationToken).ConfigureAwait(false);
            return ParseSendButton(xml);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            await RunAsync("rm -f " + UiDumpPath, cancellationToken).ConfigureAwait(false);

            if (File.Exists(localPath))
            {
                File.Delete(localPath);
            }
        }
    }

    /// <summary>Ищет кнопку отправки в разметке uiautomator и возвращает её центр.</summary>
    public static (int X, int Y)? ParseSendButton(string xml)
    {
        foreach (Match node in Regex.Matches(xml, "<node[^>]*>"))
        {
            var text = node.Groups[0].Value;
            var id = Regex.Match(text, "resource-id=\"([^\"]*)\"").Groups[1].Value;
            var label = Regex.Match(text, "content-desc=\"([^\"]*)\"").Groups[1].Value;
            var nodeText = Regex.Match(text, "text=\"([^\"]*)\"").Groups[1].Value;

            // Кнопка отправки: либо её id явно про кнопку (send_button/send_buttons),
            // либо подпись/текст ровно совпадает с «Отправить» (Send/Отправить/…).
            var lowerId = id.ToLowerInvariant();
            var lowerLabel = (label + " " + nodeText).Trim().ToLowerInvariant();

            var looksLikeSendButton = lowerId.Contains("send") &&
                                      (lowerId.Contains("button") || lowerId.Contains("btn"));

            var exactSendLabel = SendButtonLabels.Any(candidate => lowerLabel == candidate);

            if (!looksLikeSendButton && !exactSendLabel)
            {
                continue;
            }

            var bounds = Regex.Match(text, "bounds=\"\\[(\\d+),(\\d+)\\]\\[(\\d+),(\\d+)\\]\"");
            if (!bounds.Success)
            {
                continue;
            }

            var x1 = int.Parse(bounds.Groups[1].Value, CultureInfo.InvariantCulture);
            var y1 = int.Parse(bounds.Groups[2].Value, CultureInfo.InvariantCulture);
            var x2 = int.Parse(bounds.Groups[3].Value, CultureInfo.InvariantCulture);
            var y2 = int.Parse(bounds.Groups[4].Value, CultureInfo.InvariantCulture);

            return ((x1 + x2) / 2, (y1 + y2) / 2);
        }

        return null;
    }

    /// <summary>Ждёт появления исходящего сообщения с нашим текстом.</summary>
    private async Task<bool> WaitForSentAsync(string number, string text, CancellationToken cancellationToken)
    {
        var digits = ContactsService.NormalizePhone(number);

        for (var attempt = 0; attempt < 6; attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);

            var rows = await QueryAsync(
                "content://sms",
                new[] { "_id", "address", "body", "type", "date" },
                where: "type=2",
                cancellationToken,
                sort: "date DESC").ConfigureAwait(false);

            foreach (var row in rows.Take(10))
            {
                var body = row.Get("body") ?? string.Empty;
                var address = ContactsService.NormalizePhone(row.Get("address"));

                if (body.Contains((text ?? string.Empty).Trim(), StringComparison.Ordinal) &&
                    (digits.Length == 0 || address.Contains(digits) || digits.Contains(address)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Если появился диалог выбора SIM, подтверждаем первый вариант.</summary>
    private async Task<bool> ConfirmSimDialogAsync(CancellationToken cancellationToken)
    {
        var button = await FindSendButtonAsync(cancellationToken).ConfigureAwait(false);
        if (button is not null)
        {
            await RunAsync(
                string.Create(CultureInfo.InvariantCulture, $"input tap {button.Value.X} {button.Value.Y}"),
                cancellationToken).ConfigureAwait(false);
            return true;
        }

        return false;
    }

    private async Task CloseComposerAsync(CancellationToken cancellationToken)
    {
        // Пара «назад» закрывает окно сообщения, не отправляя его.
        await RunAsync("input keyevent KEYCODE_BACK", cancellationToken).ConfigureAwait(false);
        await RunAsync("input keyevent KEYCODE_BACK", cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Обозреватель файлов телефона (аналог «File browser» в MyPhoneExplorer).</summary>
public sealed class FileBrowserService
{
    private readonly IDeviceTransport _transport;

    public FileBrowserService(IDeviceTransport transport)
    {
        _transport = transport;
    }

    /// <summary>Стартовые каталоги для быстрого перехода.</summary>
    public static readonly (string Path, string Title)[] Shortcuts =
    {
        ("/sdcard", "Internal storage"),
        ("/storage/emulated/0", "Internal storage (Dual)"),
        ("/sdcard/DCIM", "DCIM"),
        ("/sdcard/Download", "Download"),
        ("/sdcard/Music", "Music"),
        ("/sdcard/Pictures", "Pictures"),
        ("/sdcard/Documents", "Documents")
    };

    public Task<IReadOnlyList<RemoteFileEntry>> ListAsync(string path, CancellationToken cancellationToken = default) =>
        _transport.ListDirectoryAsync(path, cancellationToken);

    public Task DownloadAsync(RemoteFileEntry entry, string localDirectory, CancellationToken cancellationToken = default) =>
        _transport.PullFileAsync(entry.Path, Path.Combine(localDirectory, entry.Name), cancellationToken);

    public Task UploadAsync(string localPath, string remoteDirectory, CancellationToken cancellationToken = default) =>
        _transport.PushFileAsync(localPath, remoteDirectory.TrimEnd('/') + "/" + Path.GetFileName(localPath),
            cancellationToken);

    public Task DeleteAsync(RemoteFileEntry entry, CancellationToken cancellationToken = default) =>
        _transport.DeletePathAsync(entry.Path, entry.IsDirectory, cancellationToken);

    public Task CreateFolderAsync(string parentPath, string name, CancellationToken cancellationToken = default) =>
        _transport.CreateDirectoryAsync(parentPath.TrimEnd('/') + "/" + name.Trim('/'), cancellationToken);
}

/// <summary>Входящий звонок.</summary>
public sealed record IncomingCallInfo(string? Number, string? Name, int Type, DateTimeOffset? Time);

/// <summary>Новое сообщение.</summary>
public sealed record IncomingSmsInfo(string? Address, string? Body, DateTimeOffset? Time);

/// <summary>
/// Слежение за новыми входящими звонками и сообщениями: опрашивает журнал вызовов и SMS
/// и сообщает о появившихся записях.
/// </summary>
public sealed class PhoneEventMonitor : ContentRepository
{
    private long _lastCallId;
    private long _lastSmsId;

    public PhoneEventMonitor(IDeviceTransport transport)
        : base(transport)
    {
    }

    /// <summary>Запоминает текущие записи, чтобы не показывать старые события.</summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        _lastCallId = await ReadMaxIdAsync("content://call_log/calls", cancellationToken).ConfigureAwait(false);
        _lastSmsId = await ReadMaxIdAsync("content://sms", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Возвращает новые звонки и сообщения с прошлого опроса.</summary>
    public async Task<(IReadOnlyList<IncomingCallInfo> Calls, IReadOnlyList<IncomingSmsInfo> Sms)> PollAsync(
        CancellationToken cancellationToken = default)
    {
        var calls = new List<IncomingCallInfo>();
        var sms = new List<IncomingSmsInfo>();

        try
        {
            // В журнале вызовов колонка имени называется name (cached_name в провайдере нет).
            List<ContentRow> callRows;
            try
            {
                callRows = await QueryAsync(
                    "content://call_log/calls",
                    new[] { "_id", "number", "name", "type", "date" },
                    where: "type=1 AND _id > " + _lastCallId.ToString(CultureInfo.InvariantCulture),
                    cancellationToken,
                    sort: "_id ASC").ConfigureAwait(false);
            }
            catch (DeviceCommandException)
            {
                callRows = await QueryAsync(
                    "content://call_log/calls",
                    new[] { "_id", "number", "type", "date" },
                    where: "type=1 AND _id > " + _lastCallId.ToString(CultureInfo.InvariantCulture),
                    cancellationToken,
                    sort: "_id ASC").ConfigureAwait(false);
            }

            foreach (var row in callRows)
            {
                if (row.GetLong("_id") is { } id && id > _lastCallId)
                {
                    _lastCallId = id;
                }

                calls.Add(new IncomingCallInfo(
                    row.Get("number"),
                    row.Get("name"),
                    row.GetInt("type") ?? 1,
                    row.GetLong("date") is { } millis && millis > 0
                        ? DateTimeOffset.FromUnixTimeMilliseconds(millis).ToLocalTime()
                        : null));
            }

            var smsRows = await QueryAsync(
                "content://sms",
                new[] { "_id", "address", "body", "date" },
                where: "type=1 AND _id > " + _lastSmsId.ToString(CultureInfo.InvariantCulture),
                cancellationToken,
                sort: "_id ASC").ConfigureAwait(false);

            foreach (var row in smsRows)
            {
                if (row.GetLong("_id") is { } id && id > _lastSmsId)
                {
                    _lastSmsId = id;
                }

                sms.Add(new IncomingSmsInfo(
                    row.Get("address"),
                    row.Get("body"),
                    row.GetLong("date") is { } millis && millis > 0
                        ? DateTimeOffset.FromUnixTimeMilliseconds(millis).ToLocalTime()
                        : null));
            }
        }
        catch (Exception)
        {
            // Провайдер может быть недоступен — просто пропускаем опрос.
        }

        return (calls, sms);
    }

    private async Task<long> ReadMaxIdAsync(string uri, CancellationToken cancellationToken)
    {
        try
        {
            var rows = await QueryAsync(uri, new[] { "_id" }, where: null, cancellationToken, sort: "_id DESC")
                .ConfigureAwait(false);
            return rows.FirstOrDefault()?.GetLong("_id") ?? 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
