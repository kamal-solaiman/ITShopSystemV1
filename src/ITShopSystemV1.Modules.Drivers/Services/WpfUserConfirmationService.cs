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
}
