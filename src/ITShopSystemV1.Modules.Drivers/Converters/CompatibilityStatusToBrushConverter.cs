using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Modules.Drivers.Converters;

public sealed class CompatibilityStatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush CompatibleBrush = CreateFrozen("#34D399");
    private static readonly SolidColorBrush WarningBrush = CreateFrozen("#FBBF24");
    private static readonly SolidColorBrush IncompatibleBrush = CreateFrozen("#F87171");
    private static readonly SolidColorBrush UnknownBrush = CreateFrozen("#94A3B8");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is DriverCompatibilityStatus status
            ? status switch
            {
                DriverCompatibilityStatus.Compatible => CompatibleBrush,
                DriverCompatibilityStatus.CompatibleWithWarnings => WarningBrush,
                DriverCompatibilityStatus.Incompatible => IncompatibleBrush,
                _ => UnknownBrush
            }
            : UnknownBrush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}
