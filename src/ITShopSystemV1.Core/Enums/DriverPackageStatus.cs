namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// Analysis and availability status of a discovered driver package.
/// </summary>
public enum DriverPackageStatus
{
    Analyzed = 0,
    Extractable = 1,
    FailedAnalysis = 2,
    Skipped = 3
}
