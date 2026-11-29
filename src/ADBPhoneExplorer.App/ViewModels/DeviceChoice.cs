namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>
/// A phone that can be connected to (an item of the device selection list).
/// </summary>
/// <param name="Serial">Serial number or <c>host:port</c> address.</param>
/// <param name="Model">The device model/state for the caption.</param>
/// <param name="State">The state from <c>adb devices</c>.</param>
public sealed record DeviceChoice(string Serial, string? Model, string State)
{
    /// <summary>The caption for the drop-down list.</summary>
    public string Label => string.IsNullOrWhiteSpace(Model)
        ? Serial
        : $"{Model} — {Serial}";

    /// <summary>The device is ready to use (not "offline", not "unauthorized").</summary>
    public bool IsOnline => State.Equals("Online", StringComparison.OrdinalIgnoreCase)
                            || State.Equals("device", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Label;
}
