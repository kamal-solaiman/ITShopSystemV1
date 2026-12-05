namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// Physical storage bus type reported by Windows storage descriptors.
/// </summary>
public enum StorageBusType
{
    Unknown = 0,
    Ata = 1,
    Sata = 2,
    Nvme = 3,
    Usb = 4,
    Scsi = 5,
    Raid = 6,
    Virtual = 7
}
