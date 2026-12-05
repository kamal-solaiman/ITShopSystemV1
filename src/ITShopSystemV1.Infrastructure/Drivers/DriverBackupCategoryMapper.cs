using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Maps DriverPackageCategory values to deterministic Double-Driver-style numbered backup folders.
/// </summary>
public static class DriverBackupCategoryMapper
{
    public const string BackupInfoFolderName = "Backup_Info";
    public const string ManifestFileName = "Manifest.json";

    public static string GetFolderName(DriverPackageCategory category) => category switch
    {
        DriverPackageCategory.Display => "01 - Display",
        DriverPackageCategory.Network => "02 - Net",
        DriverPackageCategory.Audio => "03 - Audio",
        DriverPackageCategory.Mouse => "04 - Mouse",
        DriverPackageCategory.Keyboard => "05 - Keyboard",
        DriverPackageCategory.System or DriverPackageCategory.Chipset => "06 - System",
        DriverPackageCategory.Storage => "07 - Storage",
        DriverPackageCategory.Volume => "08 - Volume",
        DriverPackageCategory.Processor => "09 - Processor",
        DriverPackageCategory.Bluetooth => "10 - Bluetooth",
        DriverPackageCategory.USB => "11 - USB",
        DriverPackageCategory.Printer => "12 - Printer",
        DriverPackageCategory.Camera => "13 - Camera",
        DriverPackageCategory.Monitor => "14 - Monitor",
        DriverPackageCategory.Firmware => "15 - Firmware",
        _ => "16 - Other"
    };

    public static DriverPackageCategory NormalizeBackupCategory(DriverPackageCategory category) => category switch
    {
        DriverPackageCategory.Chipset => DriverPackageCategory.System,
        DriverPackageCategory.HID or DriverPackageCategory.Unknown => DriverPackageCategory.Other,
        _ => category
    };
}
