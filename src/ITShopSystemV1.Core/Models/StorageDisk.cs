using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Represents a discovered physical storage disk.
/// </summary>
public sealed record StorageDisk
{
    public required int DiskNumber { get; init; }
    public string Model { get; init; } = "Unknown Disk";
    public string SerialNumber { get; init; } = string.Empty;
    public StorageBusType BusType { get; init; } = StorageBusType.Unknown;
    public PartitionTableStyle PartitionStyle { get; init; } = PartitionTableStyle.Unknown;
    public long TotalSizeBytes { get; init; }
    public bool IsRemovable { get; init; }
    public bool IsAccessible { get; init; }
    public string StatusMessage { get; init; } = string.Empty;
    public IReadOnlyList<StoragePartition> Partitions { get; init; } = Array.Empty<StoragePartition>();

    public string DisplayName =>
        $"Disk {DiskNumber} — {Model} ({BusType}, {StoragePartition.FormatSize(TotalSizeBytes)})";

    public override string ToString() => DisplayName;
}
