using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using ITShopSystemV1.Modules.Drivers.Models;

namespace ITShopSystemV1.Modules.Drivers.Converters;

public sealed class ActivityLevelToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush InfoBrush = CreateFrozenBrush("#94A3B8");
    private static readonly SolidColorBrush ScanBrush = CreateFrozenBrush("#38BDF8");
    private static readonly SolidColorBrush ExtractionBrush = CreateFrozenBrush("#818CF8");
    private static readonly SolidColorBrush WarningBrush = CreateFrozenBrush("#FBBF24");
    private static readonly SolidColorBrush ErrorBrush = CreateFrozenBrush("#F87171");
    private static readonly SolidColorBrush SuccessBrush = CreateFrozenBrush("#34D399");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is ActivityLogLevel level
            ? level switch
            {
                ActivityLogLevel.Scan => ScanBrush,
                ActivityLogLevel.Extraction => ExtractionBrush,
                ActivityLogLevel.Warning => WarningBrush,
                ActivityLogLevel.Error => ErrorBrush,
                ActivityLogLevel.Success => SuccessBrush,
                _ => InfoBrush
            }
            : InfoBrush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
