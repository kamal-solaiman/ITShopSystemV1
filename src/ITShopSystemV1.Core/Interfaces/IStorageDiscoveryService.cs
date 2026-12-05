using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Read-only discovery of available storage disks, partitions, and volumes.
/// Never mounts, formats, assigns drive letters, or modifies partition state.
/// </summary>
public interface IStorageDiscoveryService
{
    Task<StorageDiscoveryResult> DiscoverStorageAsync(
        IProgress<WindowsDetectionProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
