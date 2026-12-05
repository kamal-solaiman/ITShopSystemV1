using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Per-package execution outcome and Windows servicing API/CLI result for a driver restoration run.
/// </summary>
public sealed record DriverPackageRestorationResult
{
    public required string PackageId { get; init; }
    public string PackageName { get; init; } = string.Empty;
    public string OriginalInf { get; init; } = string.Empty;
    public DriverPackageCategory Category { get; init; } = DriverPackageCategory.Other;
    public string CategoryFolder { get; init; } = string.Empty;
    public string TargetWindowsPath { get; init; } = string.Empty;
    public bool IsOnlineTarget { get; init; }
    public string RestorationMethod { get; init; } = string.Empty;
    public DateTimeOffset StartedUtc { get; init; }
    public DateTimeOffset CompletedUtc { get; init; }
    public int? WindowsExitCode { get; init; }
    public string ApiResultText { get; init; } = string.Empty;
    public DriverCompatibilityStatus CompatibilityStatus { get; init; } = DriverCompatibilityStatus.UnknownCompatibility;
    public DriverPackageRestorationStatus Status { get; init; } = DriverPackageRestorationStatus.Pending;
    public string ErrorDetails { get; init; } = string.Empty;
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}
