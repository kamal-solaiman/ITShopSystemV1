using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Aggregate outcome of a Phase 6 driver restoration run.
/// </summary>
public sealed record DriverRestorationResult
{
    public OperationStatus OverallStatus { get; init; } = OperationStatus.Failed;
    public DriverRestorationMode Mode { get; init; }
    public bool IsOnlineTarget { get; init; }
    public string BackupRootPath { get; init; } = string.Empty;
    public string TargetWindowsPath { get; init; } = string.Empty;
    public string RestorationMethodSummary { get; init; } = string.Empty;
    public DateTimeOffset StartedUtc { get; init; }
    public DateTimeOffset CompletedUtc { get; init; }
    public TimeSpan Elapsed { get; init; }
    public bool WasCancelled { get; init; }
    public int TotalSelected { get; init; }
    public int InstalledCount { get; init; }
    public int AddedToOfflineImageCount { get; init; }
    public int SkippedCount { get; init; }
    public int FailedCount { get; init; }
    public int RequiresAttentionCount { get; init; }
    public string SummaryMessage { get; init; } = string.Empty;
    public IReadOnlyList<DriverPackageRestorationResult> PackageResults { get; init; } = Array.Empty<DriverPackageRestorationResult>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
}
