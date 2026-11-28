using System.Globalization;
using Avalonia.Data.Converters;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>Simple converters for XAML bindings.</summary>
public static class BoolConverters
{
    /// <summary>Inverts a boolean (binding a RadioButton to "not selected").</summary>
    public static readonly IValueConverter Not = new NotConverter();

    private sealed class NotConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is bool flag && !flag;

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is bool flag && !flag;
    }
}

/// <summary>Returns true if the string value is not empty.</summary>
public sealed class NotEmptyConverter : IValueConverter
{
    public static readonly NotEmptyConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        !string.IsNullOrWhiteSpace(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
