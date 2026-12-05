using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Extracts verified driver packages from a scanned live or offline Windows installation
/// strictly read-only on the source side.
/// </summary>
public interface IDriverExtractionService
{
    /// <summary>
    /// Detects destination folder/file conflicts before starting an extraction run.
    /// </summary>
    IReadOnlyList<string> DetectExistingConflicts(DriverExtractionRequest request);

    /// <summary>
    /// Extracts requested driver packages into the target destination and verifies completeness.
    /// </summary>
    Task<DriverExtractionResult> ExtractDriversAsync(
        DriverExtractionRequest request,
        IProgress<DriverExtractionProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
