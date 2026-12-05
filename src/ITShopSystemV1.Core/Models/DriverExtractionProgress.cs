namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Incremental progress reported during driver package extraction.
/// </summary>
public sealed record DriverExtractionProgress
{
    public double Percentage { get; init; }
    public string CurrentPackageName { get; init; } = string.Empty;
    public int ProcessedCount { get; init; }
    public int TotalCount { get; init; }
    public int SucceededCount { get; init; }
    public int FailedCount { get; init; }
    public int SkippedCount { get; init; }
    public string Message { get; init; } = string.Empty;
}
