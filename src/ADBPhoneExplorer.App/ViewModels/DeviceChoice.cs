namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>
/// Телефон, к которому можно подключиться (пункт списка выбора устройства).
/// </summary>
/// <param name="Serial">Серийный номер или адрес <c>host:port</c>.</param>
/// <param name="Model">Модель/состояние устройства для подписи.</param>
/// <param name="State">Состояние из <c>adb devices</c>.</param>
public sealed record DeviceChoice(string Serial, string? Model, string State)
{
    /// <summary>Подпись для выпадающего списка.</summary>
    public string Label => string.IsNullOrWhiteSpace(Model)
        ? Serial
        : $"{Model} — {Serial}";

    /// <summary>Устройство готово к работе (не «offline», не «unauthorized»).</summary>
    public bool IsOnline => State.Equals("Online", StringComparison.OrdinalIgnoreCase)
                            || State.Equals("device", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Label;
}
