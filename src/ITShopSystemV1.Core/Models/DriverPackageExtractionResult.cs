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
    public string SourcePath { get; init; } = string.Empty;
    public string DestinationPath { get; init; } = string.Empty;
    public OperationStatus Status { get; init; }
    public int FilesCopied { get; init; }
    public long BytesCopied { get; init; }
    public bool VerifiedInfPresent { get; init; }
    public bool VerifiedCatPresent { get; init; }
    public int VerifiedSysCount { get; init; }
    public bool Sha256Verified { get; init; }
    public string Message { get; init; } = string.Empty;
}
