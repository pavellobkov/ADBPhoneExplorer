using Avalonia.Data;
using Avalonia.Markup.Xaml;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.App.Localization;

/// <summary>
/// XAML-расширение для переводов: <c>Text="{loc:Tr 'Добавить'}"</c>.
/// Ключом служит русская строка. Расширение создаёт объект перевода и привязывается
/// к его свойству <c>Value</c>, поэтому при смене языка все открытые окна обновляются сами.
/// </summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key)
    {
        Key = key;
    }

    /// <summary>Исходная русская строка (она же ключ каталога).</summary>
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        return new Binding(nameof(LocalizedString.Value))
        {
            Source = Localizer.Instance.For(Key),
            Mode = BindingMode.OneWay,
            Priority = BindingPriority.LocalValue
        };
    }
}
