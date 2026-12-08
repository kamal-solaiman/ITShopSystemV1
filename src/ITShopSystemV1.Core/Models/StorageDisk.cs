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
    public string FirmwareRevision { get; init; } = string.Empty;
    public StorageBusType BusType { get; init; } = StorageBusType.Unknown;
    public StorageMediaType MediaType { get; init; } = StorageMediaType.Unknown;
    public PartitionTableStyle PartitionStyle { get; init; } = PartitionTableStyle.Unknown;
    public long TotalSizeBytes { get; init; }
    public int? LogicalSectorSizeBytes { get; init; }
    public int? PhysicalSectorSizeBytes { get; init; }
    public bool? SmartPredictFailure { get; init; }
    public int? TemperatureCelsius { get; init; }
    public bool IsRemovable { get; init; }
    public bool IsAccessible { get; init; }
    public string StatusMessage { get; init; } = string.Empty;
    public IReadOnlyList<StoragePartition> Partitions { get; init; } = Array.Empty<StoragePartition>();

    public int PartitionCount => Partitions.Count;

    public long AllocatedSizeBytes
    {
        get
        {
            long sum = 0;
            foreach (var part in Partitions)
            {
                if (part.TotalSizeBytes > 0)
                {
                    sum = sum > long.MaxValue - part.TotalSizeBytes ? long.MaxValue : sum + part.TotalSizeBytes;
                }
            }

            return TotalSizeBytes > 0 ? Math.Min(sum, TotalSizeBytes) : sum;
        }
    }

    public long UnallocatedSizeBytes =>
        TotalSizeBytes > 0 ? Math.Max(0, TotalSizeBytes - AllocatedSizeBytes) : 0;

    public int BitLockerPartitionCount => Partitions.Count(p => p.IsBitLockerActive);
    public bool HasBitLockerPartition => BitLockerPartitionCount > 0;
    public bool HasLockedBitLockerPartition => Partitions.Any(p => p.IsBitLockerLocked);

    public string MediaTypeDisplayName => MediaType switch
    {
        StorageMediaType.NvmeSsd => "NVMe SSD",
        StorageMediaType.Ssd => "SSD",
        StorageMediaType.Hdd => "HDD",
        StorageMediaType.Removable => "Removable",
        StorageMediaType.Virtual => "Virtual",
        _ => IsRemovable ? "Removable" : (BusType == StorageBusType.Nvme ? "NVMe SSD" : "Disk")
    };

    public string HealthDisplayText => SmartPredictFailure switch
    {
        false => "SMART OK",
        true => "Failure Predicted",
        null => "SMART N/A"
    };

    public string DisplayName =>
        $"Disk {DiskNumber} — {Model} ({BusType}, {StoragePartition.FormatSize(TotalSizeBytes)})";

    public override string ToString() => DisplayName;
}
