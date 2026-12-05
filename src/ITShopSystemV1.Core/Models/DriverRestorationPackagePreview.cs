namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Combines a validated backup package with its target-specific compatibility evaluation for preview before restoration.
/// </summary>
public sealed record DriverRestorationPackagePreview
{
    public required BackupDiscoveryPackage Package { get; init; }
    public required DriverCompatibilityEvaluation Compatibility { get; init; }
}
