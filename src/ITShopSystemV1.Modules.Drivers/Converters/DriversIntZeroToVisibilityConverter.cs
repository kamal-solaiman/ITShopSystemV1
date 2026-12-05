using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ITShopSystemV1.Modules.Drivers.Converters;

/// <summary>
/// Returns Visible when an integer count equals zero (or non-zero when Invert is true).
/// </summary>
public sealed class DriversIntZeroToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isZero = value is int count && count == 0;
        if (Invert)
        {
            isZero = !isZero;
        }

        return isZero ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
