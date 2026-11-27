using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>
/// База для сервисов, читающих данные из контент-провайдеров Android
/// через команду <c>content query</c>.
/// </summary>
public abstract class ContentRepository
{
    protected ContentRepository(IDeviceTransport transport)
    {
        Transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    protected IDeviceTransport Transport { get; }

    /// <summary>Журнал выполненных команд — используется окном «Инструменты → Журнал команд».</summary>
    public event EventHandler<string>? CommandExecuted;

    /// <summary>Выполняет <c>content query</c> и разбирает вывод.</summary>
    protected async Task<List<ContentRow>> QueryAsync(
        string uri,
        IReadOnlyList<string>? projection = null,
        string? where = null,
        CancellationToken cancellationToken = default,
        string? sort = null)
    {
        var command = ContentCommandBuilder.Query(uri, projection, where, sort);
        var result = await RunAsync(command, cancellationToken).ConfigureAwait(false);

        if (!result.Success && result.Output.Contains("Exception", StringComparison.OrdinalIgnoreCase))
        {
            throw new DeviceCommandException(command, result.ExitCode, result.Output.Trim());
        }

        return ContentQueryParser.Parse(result.Output, projection);
    }

    /// <summary>
    /// Проверяет результат команды записи и при необходимости добавляет подсказку:
    /// часть прошивок (Samsung) не принимает значения с двоеточием в <c>--bind</c> —
    /// утилита <c>content</c> отвечает «usage» и ничего не записывает.
    /// </summary>
    protected static void ThrowIfFailedWithHint(ShellResult result, string command)
    {
        if (result.Success)
        {
            return;
        }

        var details = (result.Output + " " + result.Error).Trim();

        if (ShellQuote.HasBindValueWithColon(command) &&
            (details.Contains("usage", StringComparison.OrdinalIgnoreCase) ||
             details.Contains("Binding not well formed", StringComparison.OrdinalIgnoreCase) ||
             details.Contains("IllegalArgument", StringComparison.OrdinalIgnoreCase)))
        {
            throw new DeviceCommandException(command, result.ExitCode,
                Loc.T("Значение с двоеточием прошивка телефона не принимает (так ведёт себя Samsung). " +
                      "Уберите двоеточие из поля — остальные поля сохраняются.") + " " + details);
        }

        result.ThrowIfFailed();
    }

    /// <summary>Выполняет произвольную shell-команду, логируя её.</summary>
    protected async Task<ShellResult> RunAsync(string command, CancellationToken cancellationToken = default)
    {
        CommandExecuted?.Invoke(this, command);
        return await Transport.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Читает одно значение из <c>getprop</c> или другой shell-команды.</summary>
    protected async Task<string?> ReadValueAsync(string command, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(command, cancellationToken).ConfigureAwait(false);
        var text = result.Output.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }
}
