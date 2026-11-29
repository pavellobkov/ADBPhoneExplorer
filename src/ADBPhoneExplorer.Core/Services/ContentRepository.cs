using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>
/// Base class for services reading data from Android content providers
/// through the <c>content query</c> command.
/// </summary>
public abstract class ContentRepository
{
    protected ContentRepository(IDeviceTransport transport)
    {
        Transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    protected IDeviceTransport Transport { get; }

    /// <summary>Executed command log — used by the "Tools → Command log" window.</summary>
    public event EventHandler<string>? CommandExecuted;

    /// <summary>Runs <c>content query</c> and parses the output.</summary>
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
    /// Checks the result of a write command and adds a hint when needed:
    /// some firmware (Samsung) rejects values with a colon inside <c>--bind</c> —
    /// the <c>content</c> tool answers "usage" and writes nothing.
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

    /// <summary>Runs an arbitrary shell command, logging it.</summary>
    protected async Task<ShellResult> RunAsync(string command, CancellationToken cancellationToken = default)
    {
        CommandExecuted?.Invoke(this, command);
        return await Transport.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a single value from <c>getprop</c> or another shell command.</summary>
    protected async Task<string?> ReadValueAsync(string command, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(command, cancellationToken).ConfigureAwait(false);
        var text = result.Output.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }
}
