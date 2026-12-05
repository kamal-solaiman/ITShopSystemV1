using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Read-only Windows installation detection service supporting live OS, offline volumes, and manual folder validation.
/// </summary>
public interface IWindowsDetectionService
{
    Task<WindowsInstallation?> DetectCurrentWindowsAsync(
        CancellationToken cancellationToken = default);

    Task<WindowsDetectionResult> DetectAllAsync(
        IProgress<WindowsDetectionProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WindowsInstallation>> DetectOfflineWindowsAsync(
        IEnumerable<StoragePartition> partitions,
        IProgress<WindowsDetectionProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<WindowsInstallation> ValidateManualWindowsFolderAsync(
        string folderPath,
        CancellationToken cancellationToken = default);
}
