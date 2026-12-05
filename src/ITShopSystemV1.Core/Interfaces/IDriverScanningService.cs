using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Read-only driver scanning engine supporting live Windows, offline Windows, and manually selected folders.
/// </summary>
public interface IDriverScanningService
{
    Task<DriverScanResult> ScanDriversAsync(
        WindowsInstallation target,
        IProgress<DriverScanProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
