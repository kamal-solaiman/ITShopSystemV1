namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Result of read-only storage disk and partition discovery.
/// </summary>
public sealed record StorageDiscoveryResult
{
    public IReadOnlyList<StorageDisk> Disks { get; init; } = Array.Empty<StorageDisk>();
    public IReadOnlyList<StoragePartition> Partitions { get; init; } = Array.Empty<StoragePartition>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
    public bool WasCancelled { get; init; }
}
