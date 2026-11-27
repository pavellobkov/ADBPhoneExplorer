using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>Состояние телефона в отношении звонков.</summary>
public enum CallState
{
    /// <summary>Нет активного звонка.</summary>
    Idle,

    /// <summary>Входящий звонок звонит — можно взять трубку.</summary>
    Ringing,

    /// <summary>Идёт разговор.</summary>
    OffHook,

    /// <summary>Состояние прочитать не удалось.</summary>
    Unknown
}

/// <summary>Снимок состояния звонка: состояние и номер входящего.</summary>
public sealed record CallStateSnapshot(CallState State, string? Number)
{
    public static readonly CallStateSnapshot UnknownState = new(CallState.Unknown, null);

    public bool IsRinging => State == CallState.Ringing;
}

/// <summary>
/// Управление звонком с компьютера: взять трубку / положить трубку.
/// </summary>
/// <remarks>
/// Отдельного API для этого в ADB нет, но Android реагирует на мультимедийные клавиши:
/// <c>KEYCODE_HEADSETHOOK</c> (79) принимает входящий звонок, <c>KEYCODE_ENDCALL</c> (6)
/// завершает разговор. Команды выполняются на телефоне через <c>input keyevent</c>.
/// </remarks>
public sealed class CallControlService : ContentRepository
{
    public CallControlService(IDeviceTransport transport)
        : base(transport)
    {
    }

    /// <summary>Взять трубку (принять входящий звонок).</summary>
    public async Task<bool> AnswerAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync("input keyevent KEYCODE_HEADSETHOOK", cancellationToken)
            .ConfigureAwait(false);
        return result.Success;
    }

    /// <summary>Завершить звонок (положить трубку).</summary>
    public async Task<bool> HangUpAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync("input keyevent KEYCODE_ENDCALL", cancellationToken).ConfigureAwait(false);
        return result.Success;
    }

    /// <summary>
    /// Читает текущее состояние звонка: <c>dumpsys telephony.registry</c> содержит
    /// <c>mCallState</c> (0 — нет звонка, 1 — звонит, 2 — разговор) и <c>mCallIncomingNumber</c>.
    /// </summary>
    public async Task<CallStateSnapshot> ReadStateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await RunAsync(
                "dumpsys telephony.registry | grep -E 'mCallState|mCallIncomingNumber'",
                cancellationToken).ConfigureAwait(false);

            if (!result.Success || string.IsNullOrWhiteSpace(result.Output))
            {
                return CallStateSnapshot.UnknownState;
            }

            return ParseState(result.Output);
        }
        catch (Exception)
        {
            return CallStateSnapshot.UnknownState;
        }
    }

    /// <summary>Разбирает вывод <c>dumpsys telephony.registry</c> (вынесено для тестов).</summary>
    public static CallStateSnapshot ParseState(string dumpsysOutput)
    {
        var states = new List<int>();
        string? number = null;

        foreach (var raw in dumpsysOutput.Split('\n'))
        {
            var line = raw.Trim();
            var index = line.IndexOf('=');
            if (index <= 0)
            {
                continue;
            }

            var key = line[..index].Trim();
            var value = line[(index + 1)..].Trim();

            if (key.EndsWith("mCallState", StringComparison.Ordinal))
            {
                if (int.TryParse(value, out var state))
                {
                    states.Add(state);
                }
            }
            else if (key.EndsWith("mCallIncomingNumber", StringComparison.Ordinal)
                     && !string.IsNullOrWhiteSpace(value))
            {
                number ??= value;
            }
        }

        var callState = states.Contains(1)
            ? CallState.Ringing
            : states.Contains(2)
                ? CallState.OffHook
                : states.Count > 0
                    ? CallState.Idle
                    : CallState.Unknown;

        return new CallStateSnapshot(callState, number);
    }

    /// <summary>Позвонить на номер (открывает набор номера на телефоне).</summary>
    public async Task<bool> DialAsync(string number, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(number))
        {
            return false;
        }

        var command = "am start -a android.intent.action.CALL -d " +
                      ShellQuote.QuoteIfNeeded("tel:" + number.Replace(" ", string.Empty, StringComparison.Ordinal));
        var result = await RunAsync(command, cancellationToken).ConfigureAwait(false);
        return result.Success;
    }
}
