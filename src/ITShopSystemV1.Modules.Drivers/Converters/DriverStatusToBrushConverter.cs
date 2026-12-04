using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using ITShopSystemV1.Modules.Drivers.Models;

namespace ITShopSystemV1.Modules.Drivers.Converters;

public sealed class DriverStatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush AnalyzedBrush = CreateFrozenBrush("#0EA5E9");
    private static readonly SolidColorBrush ExtractableBrush = CreateFrozenBrush("#10B981");
    private static readonly SolidColorBrush FailedBrush = CreateFrozenBrush("#EF4444");
    private static readonly SolidColorBrush PreviewBrush = CreateFrozenBrush("#F59E0B");
    private static readonly SolidColorBrush DefaultBrush = CreateFrozenBrush("#64748B");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is DriverAnalysisStatus status
            ? status switch
            {
                DriverAnalysisStatus.Analyzed => AnalyzedBrush,
                DriverAnalysisStatus.Extractable => ExtractableBrush,
                DriverAnalysisStatus.FailedAnalysis => FailedBrush,
                DriverAnalysisStatus.PreviewSample => PreviewBrush,
                _ => DefaultBrush
            }
            : DefaultBrush;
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
