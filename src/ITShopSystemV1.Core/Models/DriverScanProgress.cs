namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Reports incremental progress during a live or offline driver scan.
/// </summary>
public sealed record DriverScanProgress
{
    public double Percentage { get; init; }
    public string Stage { get; init; } = string.Empty;
    public string CurrentItem { get; init; } = string.Empty;
    public int DiscoveredCount { get; init; }
    public int TotalCount { get; init; }
    public string Message { get; init; } = string.Empty;
}
