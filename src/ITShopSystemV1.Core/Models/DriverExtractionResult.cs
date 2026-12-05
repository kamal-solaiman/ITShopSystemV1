using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Aggregate result produced by a Phase 5 driver extraction operation.
/// </summary>
public sealed record DriverExtractionResult
{
    public OperationStatus Status { get; init; } = OperationStatus.Failed;
    public bool IsOnlineTarget { get; init; }
    public string DestinationRoot { get; init; } = string.Empty;
    public int TotalRequested { get; init; }
    public int SucceededCount { get; init; }
    public int FailedCount { get; init; }
    public int SkippedCount { get; init; }
    public long TotalBytesCopied { get; init; }
    public TimeSpan Elapsed { get; init; }
    public bool WasCancelled { get; init; }
    public string SummaryMessage { get; init; } = string.Empty;
    public IReadOnlyList<DriverPackageExtractionResult> PackageResults { get; init; } = Array.Empty<DriverPackageExtractionResult>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
}
