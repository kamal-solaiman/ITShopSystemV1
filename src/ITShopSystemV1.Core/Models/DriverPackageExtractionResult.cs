using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Per-package outcome and integrity verification details for an extraction run.
/// </summary>
public sealed record DriverPackageExtractionResult
{
    public required string PackageId { get; init; }
    public string DriverName { get; init; } = string.Empty;
    public string InfName { get; init; } = string.Empty;
    public string OriginalInfName { get; init; } = string.Empty;
    public string PublishedInfName { get; init; } = string.Empty;
    public string ProviderName { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string DriverClass { get; init; } = string.Empty;
    public string ClassGuid { get; init; } = string.Empty;
    public DriverPackageCategory Category { get; init; } = DriverPackageCategory.Other;
    public string CategoryFolder { get; init; } = string.Empty;
    public string PackageSource { get; init; } = string.Empty;
    public string SourcePath { get; init; } = string.Empty;
    public string DestinationPath { get; init; } = string.Empty;
    public OperationStatus Status { get; init; }
    public int FilesCopied { get; init; }
    public long BytesCopied { get; init; }
    public bool VerifiedInfPresent { get; init; }
    public bool VerifiedCatPresent { get; init; }
    public int VerifiedSysCount { get; init; }
    public bool Sha256Verified { get; init; }
    public IReadOnlyList<string> AssociatedHardwareIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> AssociatedDeviceDescriptions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ExtractedFileHashInfo> FileHashes { get; init; } = Array.Empty<ExtractedFileHashInfo>();
    public string Message { get; init; } = string.Empty;
}
