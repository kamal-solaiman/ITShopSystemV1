using System.Windows;
using ITShopSystemV1.Modules.Drivers.Interfaces;

namespace ITShopSystemV1.Modules.Drivers.Services;

/// <summary>
/// WPF MessageBox-backed implementation of IUserConfirmationService.
/// </summary>
public sealed class WpfUserConfirmationService : IUserConfirmationService
{
    public ExistingDestinationChoice ConfirmExistingDestination(int conflictCount, string samplePath)
    {
        var message =
            $"{conflictCount} target driver package folder(s) already exist at the destination (for example:\n{samplePath}).\n\n" +
            "Yes = Overwrite existing package files\n" +
            "No = Skip existing packages and extract only new ones\n" +
            "Cancel = Cancel extraction";

        var result = MessageBox.Show(
            message,
            "Existing Driver Packages Found",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        return result switch
        {
            MessageBoxResult.Yes => ExistingDestinationChoice.Overwrite,
            MessageBoxResult.No => ExistingDestinationChoice.SkipExisting,
            _ => ExistingDestinationChoice.Cancel
        };
    }

    public bool ConfirmDriverRestoration(DriverRestorationConfirmationInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);

        var modeNotice = info.IsOnlineTarget
            ? "Target Mode: Currently Running Windows (PnPUtil package installation)"
            : "Target Mode: Offline Windows Image (DISM /Add-Driver servicing — will not boot or activate OS)";

        var warningBlock = info.WarningCount > 0 || info.IncompatibleSkippedCount > 0
            ? $"\nWarnings: {info.WarningCount} warning(s); {info.IncompatibleSkippedCount} incompatible package(s) will be skipped." +
              (string.IsNullOrWhiteSpace(info.SampleWarnings) ? string.Empty : $"\n{info.SampleWarnings}")
            : string.Empty;

        var message =
            $"You are about to restore {info.PackageCount} driver package(s).\n\n" +
            $"{modeNotice}\n" +
            $"Target Windows: {info.TargetWindowsDisplay}\n" +
            $"Target Path: {info.TargetWindowsPath}\n" +
            $"Method: {info.RestorationMethod}\n" +
            $"{warningBlock}\n\n" +
            "Windows driver signature enforcement will NOT be bypassed.\n" +
            "Proceed with driver restoration?";

        var result = MessageBox.Show(
            message,
            "Confirm Driver Restoration",
            MessageBoxButton.YesNo,
            info.WarningCount > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question,
            MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }
}
