using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Summary and per-package validation details produced when opening and validating a driver backup folder.
/// </summary>
public sealed record DriverBackupDiscoveryResult
{
    public string BackupRootPath { get; init; } = string.Empty;
    public string ManifestPath { get; init; } = string.Empty;
    public bool HasManifest { get; init; }
    public bool ManifestCorrupted { get; init; }
    public bool UsedFallbackDiscovery { get; init; }
    public BackupValidationStatus ValidationStatus { get; init; } = BackupValidationStatus.Invalid;
    public string ValidationSummary { get; init; } = string.Empty;
    public string ComputerModel { get; init; } = string.Empty;
    public DateTimeOffset? GeneratedUtc { get; init; }
    public string SourceWindowsPath { get; init; } = string.Empty;
    public bool IsOnlineSource { get; init; }
    public int UniquePackagesCount { get; init; }
    public int AssociatedDevicesCount { get; init; }
    public int CategoriesCount { get; init; }
    public int VerifiedPackagesCount { get; init; }
    public int IncompleteOrFailedPackagesCount { get; init; }
    public IReadOnlyList<CategoryExtractionSummary> Categories { get; init; } = Array.Empty<CategoryExtractionSummary>();
    public IReadOnlyList<BackupDiscoveryPackage> Packages { get; init; } = Array.Empty<BackupDiscoveryPackage>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
}
