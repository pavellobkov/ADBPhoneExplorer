using System.Globalization;
using Avalonia.Data.Converters;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>Простые конвертеры для привязок XAML.</summary>
public static class BoolConverters
{
    /// <summary>Инвертирует boolean (привязка RadioButton к «не выбран»).</summary>
    public static readonly IValueConverter Not = new NotConverter();

    private sealed class NotConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is bool flag && !flag;

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is bool flag && !flag;
    }
}

/// <summary>Возвращает true, если строковое значение не пустое.</summary>
public sealed class NotEmptyConverter : IValueConverter
{
    public static readonly NotEmptyConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        !string.IsNullOrWhiteSpace(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
