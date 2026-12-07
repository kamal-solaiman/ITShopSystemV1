using System.IO;
using System.Security.Cryptography;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Verifies extracted driver package completeness by checking file existence, byte sizes,
/// INF/CAT/SYS presence, and streaming SHA-256 hashes.
/// </summary>
public sealed class DriverPackageVerifier : IPackageIntegrityVerifier
{
    private const int BufferSize = 81920;

    public async Task<PackageVerificationResult> VerifyAsync(
        IReadOnlyList<ExtractedFileExpectation> files,
        bool expectCatalogFile,
        bool verifySha256,
        CancellationToken cancellationToken = default)
    {
        if (files is null || files.Count == 0)
        {
            return new PackageVerificationResult
            {
                IsValid = false,
                FailureReason = "No files were extracted for verification."
            };
        }

        var infPresent = false;
        var catPresent = false;
        var sysCount = 0;
        var hashes = new List<ExtractedFileHashInfo>(files.Count);

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!File.Exists(file.DestinationFilePath))
            {
                return new PackageVerificationResult
                {
                    IsValid = false,
                    VerifiedInfPresent = infPresent,
                    VerifiedCatPresent = catPresent,
                    VerifiedSysCount = sysCount,
                    FailureReason = $"Missing extracted file: {Path.GetFileName(file.DestinationFilePath)}"
                };
            }

            var destInfo = new FileInfo(file.DestinationFilePath);
            if (destInfo.Length != file.ExpectedLength)
            {
                return new PackageVerificationResult
                {
                    IsValid = false,
                    VerifiedInfPresent = infPresent,
                    VerifiedCatPresent = catPresent,
                    VerifiedSysCount = sysCount,
                    FailureReason = $"Size mismatch for '{Path.GetFileName(file.DestinationFilePath)}': expected {file.ExpectedLength} bytes, got {destInfo.Length} bytes."
                };
            }

            // When the copy step already hashed the source while reading it (single pass), reuse that value
            // instead of reading the source again.
            var precomputedSourceHex = string.IsNullOrWhiteSpace(file.PrecomputedSourceSha256)
                ? null
                : file.PrecomputedSourceSha256.Trim().ToUpperInvariant();

            string sha256Hex;
            if (verifySha256)
            {
                var destHash = await ComputeSha256Async(file.DestinationFilePath, cancellationToken).ConfigureAwait(false);
                var destHex = Convert.ToHexString(destHash);

                var sourceHex = precomputedSourceHex
                    ?? Convert.ToHexString(await ComputeSha256Async(file.SourceFilePath, cancellationToken).ConfigureAwait(false));

                if (!string.Equals(sourceHex, destHex, StringComparison.OrdinalIgnoreCase))
                {
                    return new PackageVerificationResult
                    {
                        IsValid = false,
                        VerifiedInfPresent = infPresent,
                        VerifiedCatPresent = catPresent,
                        VerifiedSysCount = sysCount,
                        Sha256Verified = false,
                        FailureReason = $"SHA-256 hash mismatch for '{Path.GetFileName(file.DestinationFilePath)}'."
                    };
                }

                sha256Hex = destHex;
            }
            else if (precomputedSourceHex is not null)
            {
                sha256Hex = precomputedSourceHex;
            }
            else
            {
                var destHash = await ComputeSha256Async(file.DestinationFilePath, cancellationToken).ConfigureAwait(false);
                sha256Hex = Convert.ToHexString(destHash);
            }

            hashes.Add(new ExtractedFileHashInfo
            {
                RelativePath = file.RelativePath,
                SizeBytes = destInfo.Length,
                Sha256 = sha256Hex
            });

            if (file.DestinationFilePath.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
            {
                infPresent = true;
            }
            else if (file.DestinationFilePath.EndsWith(".cat", StringComparison.OrdinalIgnoreCase))
            {
                catPresent = true;
            }
            else if (file.DestinationFilePath.EndsWith(".sys", StringComparison.OrdinalIgnoreCase))
            {
                sysCount++;
            }
        }

        if (!infPresent)
        {
            return new PackageVerificationResult
            {
                IsValid = false,
                VerifiedInfPresent = false,
                VerifiedCatPresent = catPresent,
                VerifiedSysCount = sysCount,
                Sha256Verified = verifySha256,
                FileHashes = hashes,
                FailureReason = "Extracted package is missing its required .inf setup file."
            };
        }

        if (expectCatalogFile && !catPresent)
        {
            return new PackageVerificationResult
            {
                IsValid = false,
                VerifiedInfPresent = true,
                VerifiedCatPresent = false,
                VerifiedSysCount = sysCount,
                Sha256Verified = verifySha256,
                FileHashes = hashes,
                FailureReason = "Extracted package is missing its expected .cat catalog signature file."
            };
        }

        return new PackageVerificationResult
        {
            IsValid = true,
            VerifiedInfPresent = infPresent,
            VerifiedCatPresent = catPresent,
            VerifiedSysCount = sysCount,
            Sha256Verified = verifySha256,
            FileHashes = hashes
        };
    }

    private static async Task<byte[]> ComputeSha256Async(string filePath, CancellationToken cancellationToken)
    {
        using var sha256 = SHA256.Create();
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            BufferSize,
            useAsync: true);

        return await sha256.ComputeHashAsync(stream, cancellationToken).ConfigureAwait(false);
    }
}
