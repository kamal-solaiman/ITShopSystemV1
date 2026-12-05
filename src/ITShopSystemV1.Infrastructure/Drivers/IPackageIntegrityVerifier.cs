namespace ITShopSystemV1.Infrastructure.Drivers;

public sealed record ExtractedFileExpectation(
    string SourceFilePath,
    string DestinationFilePath,
    long ExpectedLength);

public sealed record PackageVerificationResult
{
    public bool IsValid { get; init; }
    public bool VerifiedInfPresent { get; init; }
    public bool VerifiedCatPresent { get; init; }
    public int VerifiedSysCount { get; init; }
    public bool Sha256Verified { get; init; }
    public string FailureReason { get; init; } = string.Empty;
}

/// <summary>
/// Verifies extracted driver package completeness, required INF/CAT/SYS files, sizes, and optional SHA-256 hashes.
/// </summary>
public interface IPackageIntegrityVerifier
{
    Task<PackageVerificationResult> VerifyAsync(
        IReadOnlyList<ExtractedFileExpectation> files,
        bool expectCatalogFile,
        bool verifySha256,
        CancellationToken cancellationToken = default);
}
