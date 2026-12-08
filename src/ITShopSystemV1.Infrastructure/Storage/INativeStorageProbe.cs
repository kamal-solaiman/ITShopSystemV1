using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Storage;

/// <summary>
/// Read-only snapshot of a Windows volume returned by native storage probing.
/// </summary>
public sealed record NativeVolumeSnapshot
{
    public required string VolumeGuidPath { get; init; }
    public IReadOnlyList<string> MountPaths { get; init; } = Array.Empty<string>();
    public string VolumeLabel { get; init; } = string.Empty;
    public string FileSystem { get; init; } = string.Empty;
    public string VolumeSerialNumber { get; init; } = string.Empty;
    public long TotalSizeBytes { get; init; }
    public long? FreeSpaceBytes { get; init; }
    public long? StartingOffsetBytes { get; init; }
    public int? DiskNumber { get; init; }
    public int? PartitionNumber { get; init; }
    public PartitionTableStyle PartitionStyle { get; init; } = PartitionTableStyle.Unknown;
    public string PartitionTypeName { get; init; } = string.Empty;
    public string GptPartitionName { get; init; } = string.Empty;
    public bool IsActiveBootPartition { get; init; }
    public bool IsSystemOrReserved { get; init; }
    public bool IsRemovable { get; init; }
    public bool IsAccessible { get; init; }
    public string AccessibilityNote { get; init; } = string.Empty;
    public BitLockerVolumeInfo? BitLocker { get; init; }
}

/// <summary>
/// Read-only snapshot of a physical partition layout entry.
/// </summary>
public sealed record NativeDiskPartitionSnapshot
{
    public required int DiskNumber { get; init; }
    public required int PartitionNumber { get; init; }
    public long StartingOffset { get; init; }
    public long PartitionLengthBytes { get; init; }
    public PartitionTableStyle PartitionStyle { get; init; } = PartitionTableStyle.Unknown;
    public string PartitionTypeName { get; init; } = string.Empty;
    public string GptPartitionName { get; init; } = string.Empty;
    public bool IsActiveBootPartition { get; init; }
    public bool IsSystemOrReserved { get; init; }
}

/// <summary>
/// Read-only snapshot of a physical disk and its partition table entries.
/// </summary>
public sealed record NativeDiskSnapshot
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
    public IReadOnlyList<NativeDiskPartitionSnapshot> Partitions { get; init; } = Array.Empty<NativeDiskPartitionSnapshot>();
}

/// <summary>
/// Abstracts low-level OS volume and disk enumeration for read-only storage discovery and unit testing.
/// </summary>
public interface INativeStorageProbe
{
    IReadOnlyList<NativeVolumeSnapshot> EnumerateVolumes(CancellationToken cancellationToken);
    IReadOnlyList<NativeDiskSnapshot> EnumeratePhysicalDisks(IEnumerable<int> candidateDiskNumbers, CancellationToken cancellationToken);
}
