using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ITShopSystemV1.Modules.Drivers.Converters;

public sealed class DriversNullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var hasValue = value is not null;
        if (value is string text)
        {
            hasValue = !string.IsNullOrWhiteSpace(text);
        }

        var invert = Invert || string.Equals(parameter?.ToString(), "Invert", StringComparison.OrdinalIgnoreCase);
        if (invert)
        {
            hasValue = !hasValue;
        }

        return hasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
