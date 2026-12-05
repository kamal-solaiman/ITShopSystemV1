namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Aggregated result returned by a driver scanning operation.
/// </summary>
public sealed record DriverScanResult
{
    public required string TargetWindowsPath { get; init; }
    public bool IsOnlineTarget { get; init; }
    public IReadOnlyList<DriverPackageInfo> Packages { get; init; } = Array.Empty<DriverPackageInfo>();
    public IReadOnlyList<DriverScanIssue> Issues { get; init; } = Array.Empty<DriverScanIssue>();
    public IReadOnlyList<string> Limitations { get; init; } = Array.Empty<string>();
    public TimeSpan Elapsed { get; init; }
    public bool WasCancelled { get; init; }
    public bool TargetInvalid { get; init; }
    public string SummaryMessage { get; init; } = string.Empty;
}
