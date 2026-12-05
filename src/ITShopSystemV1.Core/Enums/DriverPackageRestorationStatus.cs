namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// Per-package restoration lifecycle status.
/// </summary>
public enum DriverPackageRestorationStatus
{
    Pending = 0,
    Validating = 1,
    Installing = 2,
    Installed = 3,
    AddedToOfflineImage = 4,
    Skipped = 5,
    Failed = 6,
    Cancelled = 7,
    RequiresAttention = 8
}
