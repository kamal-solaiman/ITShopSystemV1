using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Compatibility evaluation of a single backup driver package against a selected target Windows installation.
/// </summary>
public sealed record DriverCompatibilityEvaluation
{
    public required string PackageId { get; init; }
    public DriverCompatibilityStatus Status { get; init; } = DriverCompatibilityStatus.UnknownCompatibility;
    public bool IsEligible { get; init; }
    public string Summary { get; init; } = string.Empty;
    public string TargetArchitecture { get; init; } = "Unavailable";
    public string DriverArchitecture { get; init; } = "Unavailable";
    public bool MatchesTargetArchitecture { get; init; }
    public bool HasHardwareAssociations { get; init; }
    public string ExistingInstalledVersion { get; init; } = string.Empty;
    public bool IsOlderThanInstalled { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> BlockingReasons { get; init; } = Array.Empty<string>();
}
