using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Storage;

/// <summary>
/// Read-only probe that resolves BitLocker Drive Encryption status across discovered partitions.
/// </summary>
public interface IBitLockerProbe
{
    IReadOnlyDictionary<string, BitLockerVolumeInfo> ProbePartitions(
        IReadOnlyList<StoragePartition> partitions,
        IReadOnlyList<NativeDiskSnapshot> disks,
        CancellationToken cancellationToken);
}
