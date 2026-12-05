using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Validated driver package entry discovered inside a backup directory (from Manifest.json or safe fallback inspection).
/// </summary>
public sealed record BackupDiscoveryPackage
{
    public required string PackageId { get; init; }
    public string PackageDirectory { get; init; } = string.Empty;
    public string FullPackagePath { get; init; } = string.Empty;
    public string InfPath { get; init; } = string.Empty;
    public string DriverName { get; init; } = string.Empty;
    public string OriginalInf { get; init; } = string.Empty;
    public string PublishedInf { get; init; } = string.Empty;
    public string Provider { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string DriverClass { get; init; } = string.Empty;
    public string ClassGuid { get; init; } = string.Empty;
    public DriverPackageCategory Category { get; init; } = DriverPackageCategory.Other;
    public string CategoryFolder { get; init; } = string.Empty;
    public string Architecture { get; init; } = "Unavailable";
    public string DigitalSignature { get; init; } = "Unavailable";
    public long SizeBytes { get; init; }
    public bool HasManifestRecord { get; init; }
    public string ManifestVerificationStatus { get; init; } = string.Empty;
    public bool IsVerified { get; init; }
    public bool Sha256Verified { get; init; }
    public bool IsValidForRestoration { get; init; }
    public IReadOnlyList<string> AssociatedHardwareIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> AssociatedDeviceDescriptions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ExtractedFileHashInfo> FileHashes { get; init; } = Array.Empty<ExtractedFileHashInfo>();
    public IReadOnlyList<string> IncludedFiles { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ValidationWarnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ValidationErrors { get; init; } = Array.Empty<string>();
}
