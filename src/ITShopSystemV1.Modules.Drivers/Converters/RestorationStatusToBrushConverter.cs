using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Modules.Drivers.Converters;

public sealed class RestorationStatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush SuccessBrush = CreateFrozen("#34D399");
    private static readonly SolidColorBrush OfflineBrush = CreateFrozen("#60A5FA");
    private static readonly SolidColorBrush ActiveBrush = CreateFrozen("#93C5FD");
    private static readonly SolidColorBrush WarningBrush = CreateFrozen("#FBBF24");
    private static readonly SolidColorBrush ErrorBrush = CreateFrozen("#F87171");
    private static readonly SolidColorBrush MutedBrush = CreateFrozen("#94A3B8");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is DriverPackageRestorationStatus status
            ? status switch
            {
                DriverPackageRestorationStatus.Installed => SuccessBrush,
                DriverPackageRestorationStatus.AddedToOfflineImage => OfflineBrush,
                DriverPackageRestorationStatus.Validating or DriverPackageRestorationStatus.Installing => ActiveBrush,
                DriverPackageRestorationStatus.Skipped or DriverPackageRestorationStatus.RequiresAttention or DriverPackageRestorationStatus.Cancelled => WarningBrush,
                DriverPackageRestorationStatus.Failed => ErrorBrush,
                _ => MutedBrush
            }
            : MutedBrush;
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
