namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Root schema serialized to Backup_Info/Manifest.json for organized driver backups.
/// </summary>
public sealed record DriverBackupManifest
{
    public string SchemaVersion { get; init; } = "1.0";
    public DateTimeOffset GeneratedUtc { get; init; } = DateTimeOffset.UtcNow;
    public string ComputerModel { get; init; } = string.Empty;
    public string SourceWindowsPath { get; init; } = string.Empty;
    public bool IsOnlineSource { get; init; }
    public int UniquePackagesCount { get; init; }
    public int AssociatedDevicesCount { get; init; }
    public int DuplicatePackagesAvoided { get; init; }
    public int CategoriesCount { get; init; }
    public IReadOnlyList<CategoryExtractionSummary> Categories { get; init; } = Array.Empty<CategoryExtractionSummary>();
    public IReadOnlyList<DriverBackupManifestPackage> Packages { get; init; } = Array.Empty<DriverBackupManifestPackage>();
}

public sealed record DriverBackupManifestPackage
{
    public required string PackageId { get; init; }
    public string PackageDirectory { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string CategoryFolder { get; init; } = string.Empty;
    public string Provider { get; init; } = string.Empty;
    public string OriginalInf { get; init; } = string.Empty;
    public string PublishedInf { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string DriverClass { get; init; } = string.Empty;
    public string ClassGuid { get; init; } = string.Empty;
    public IReadOnlyList<string> AssociatedHardwareIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> AssociatedDeviceDescriptions { get; init; } = Array.Empty<string>();
    public DriverBackupManifestSource Source { get; init; } = new();
    public DriverBackupManifestVerification Verification { get; init; } = new();
    public IReadOnlyList<ExtractedFileHashInfo> FileHashes { get; init; } = Array.Empty<ExtractedFileHashInfo>();
}

public sealed record DriverBackupManifestSource
{
    public string PackageSource { get; init; } = string.Empty;
    public string SourcePath { get; init; } = string.Empty;
    public bool IsOnlineSource { get; init; }
}

public sealed record DriverBackupManifestVerification
{
    public string Status { get; init; } = string.Empty;
    public bool VerifiedInfPresent { get; init; }
    public bool VerifiedCatPresent { get; init; }
    public int VerifiedSysCount { get; init; }
    public bool Sha256Verified { get; init; }
    public string Message { get; init; } = string.Empty;
}
