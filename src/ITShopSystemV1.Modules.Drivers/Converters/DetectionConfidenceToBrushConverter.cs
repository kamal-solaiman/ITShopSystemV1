using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Modules.Drivers.Converters;

public sealed class DetectionConfidenceToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush ValidBrush = CreateFrozenBrush("#10B981");
    private static readonly SolidColorBrush PossibleBrush = CreateFrozenBrush("#F59E0B");
    private static readonly SolidColorBrush IncompleteBrush = CreateFrozenBrush("#F97316");
    private static readonly SolidColorBrush InvalidBrush = CreateFrozenBrush("#EF4444");
    private static readonly SolidColorBrush UnavailableBrush = CreateFrozenBrush("#64748B");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is WindowsDetectionConfidence confidence
            ? confidence switch
            {
                WindowsDetectionConfidence.ValidInstallation => ValidBrush,
                WindowsDetectionConfidence.PossibleInstallation => PossibleBrush,
                WindowsDetectionConfidence.IncompleteInstallation => IncompleteBrush,
                WindowsDetectionConfidence.NotAWindowsInstallation => InvalidBrush,
                WindowsDetectionConfidence.AccessDenied => InvalidBrush,
                _ => UnavailableBrush
            }
            : UnavailableBrush;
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
