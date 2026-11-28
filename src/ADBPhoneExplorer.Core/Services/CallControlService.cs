using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Services;

/// <summary>Phone call state.</summary>
public enum CallState
{
    /// <summary>No active call.</summary>
    Idle,

    /// <summary>An incoming call is ringing — it can be answered.</summary>
    Ringing,

    /// <summary>A call is in progress.</summary>
    OffHook,

    /// <summary>The state could not be read.</summary>
    Unknown
}

/// <summary>Call state snapshot: the state and the incoming number.</summary>
public sealed record CallStateSnapshot(CallState State, string? Number)
{
    public static readonly CallStateSnapshot UnknownState = new(CallState.Unknown, null);

    public bool IsRinging => State == CallState.Ringing;
}

/// <summary>
/// Call control from the computer: answer / hang up.
/// </summary>
/// <remarks>
/// ADB has no dedicated API for this, but Android reacts to media keys:
/// <c>KEYCODE_HEADSETHOOK</c> (79) answers an incoming call, <c>KEYCODE_ENDCALL</c> (6)
/// ends the call. The commands are executed on the phone via <c>input keyevent</c>.
/// </remarks>
public sealed class CallControlService : ContentRepository
{
    public CallControlService(IDeviceTransport transport)
        : base(transport)
    {
    }

    /// <summary>Answer (accept an incoming call).</summary>
    public async Task<bool> AnswerAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync("input keyevent KEYCODE_HEADSETHOOK", cancellationToken)
            .ConfigureAwait(false);
        return result.Success;
    }

    /// <summary>End the call (hang up).</summary>
    public async Task<bool> HangUpAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync("input keyevent KEYCODE_ENDCALL", cancellationToken).ConfigureAwait(false);
        return result.Success;
    }

    /// <summary>
    /// Reads the current call state: <c>dumpsys telephony.registry</c> contains
    /// <c>mCallState</c> (0 — no call, 1 — ringing, 2 — in call) and <c>mCallIncomingNumber</c>.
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

    /// <summary>Parses the output of <c>dumpsys telephony.registry</c> (extracted for tests).</summary>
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

    /// <summary>Call a number (opens the dialer on the phone).</summary>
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
