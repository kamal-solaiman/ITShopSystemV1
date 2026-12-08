using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace ITShopSystemV1.App.Converters;

/// <summary>
/// Maps a 0-100 storage or memory usage percentage to blue (normal), amber (high), or red (critical).
/// </summary>
public sealed class UsageLevelToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush NormalBrush = Freeze(0x25, 0x63, 0xEB);
    private static readonly SolidColorBrush HighBrush = Freeze(0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush CriticalBrush = Freeze(0xEF, 0x44, 0x44);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var pct = value switch
        {
            double d => d,
            float f => f,
            int i => i,
            _ => 0.0
        };

        if (pct >= 92.0) return CriticalBrush;
        if (pct >= 80.0) return HighBrush;
        return NormalBrush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
