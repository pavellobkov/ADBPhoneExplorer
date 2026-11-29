using Avalonia.Data;
using Avalonia.Markup.Xaml;
using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.App.Localization;

/// <summary>
/// XAML markup extension for translations: <c>Text="{loc:Tr 'Добавить'}"</c>.
/// The key is a Russian source string ("Добавить" is rendered as "Add" in English). The extension creates a translation object and binds
/// to its <c>Value</c> property, so all open windows update themselves when the language changes.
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

    /// <summary>The original Russian string (also the catalog key).</summary>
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
