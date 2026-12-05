using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Progress snapshot reported during driver backup discovery or package restoration.
/// </summary>
public sealed record DriverRestorationProgress
{
    public double Percentage { get; init; }
    public string CurrentPackageName { get; init; } = string.Empty;
    public DriverPackageRestorationStatus CurrentStatus { get; init; } = DriverPackageRestorationStatus.Pending;
    public int ProcessedCount { get; init; }
    public int TotalCount { get; init; }
    public int InstalledCount { get; init; }
    public int AddedOfflineCount { get; init; }
    public int SkippedCount { get; init; }
    public int FailedCount { get; init; }
    public int RequiresAttentionCount { get; init; }
    public string Message { get; init; } = string.Empty;
}
