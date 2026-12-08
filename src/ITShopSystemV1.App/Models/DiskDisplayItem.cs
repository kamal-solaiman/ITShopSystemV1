using System.Collections.ObjectModel;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Core.Mvvm;

namespace ITShopSystemV1.App.Models;

/// <summary>
/// Expandable presentation model for a physical disk and its nested partitions on the Home dashboard.
/// </summary>
public sealed class DiskDisplayItem : ObservableObject
{
    private bool _isExpanded = true;
    private bool _hasVisiblePartitions;
    private string _emptyPartitionsMessage = string.Empty;

    private DiskDisplayItem(
        StorageDisk disk,
        IReadOnlyList<PartitionDisplayItem> allPartitions,
        bool showSystemPartitions)
    {
        DiskNumber = disk.DiskNumber;
        DiskBadgeText = $"DISK {disk.DiskNumber}";
        Model = string.IsNullOrWhiteSpace(disk.Model) ? $"PhysicalDrive{disk.DiskNumber}" : disk.Model;
        MediaTypeText = disk.MediaTypeDisplayName;
        BusTypeText = FormatBusType(disk.BusType);
        PartitionStyleText = disk.PartitionStyle == PartitionTableStyle.Unknown
            ? "Unknown"
            : disk.PartitionStyle.ToString().ToUpperInvariant();
        ScopeText = disk.IsRemovable ? "Removable" : "Internal / Fixed";
        TotalSizeText = disk.TotalSizeBytes > 0
            ? StoragePartition.FormatSize(disk.TotalSizeBytes)
            : "Size unknown";

        var allocated = disk.AllocatedSizeBytes;
        var unallocated = disk.UnallocatedSizeBytes;
        AllocatedPercentage = disk.TotalSizeBytes > 0
            ? Math.Clamp((double)allocated / disk.TotalSizeBytes * 100.0, 0.0, 100.0)
            : 0.0;

        if (disk.TotalSizeBytes > 0)
        {
            AllocationSummaryText = unallocated >= 16L * 1024 * 1024
                ? $"{StoragePartition.FormatSize(allocated)} allocated • {StoragePartition.FormatSize(unallocated)} unallocated"
                : $"{StoragePartition.FormatSize(allocated)} allocated";
        }
        else
        {
            AllocationSummaryText = "Disk capacity unavailable";
        }

        SerialNumberText = string.IsNullOrWhiteSpace(disk.SerialNumber) ? "Not reported" : disk.SerialNumber;
        FirmwareRevisionText = string.IsNullOrWhiteSpace(disk.FirmwareRevision) ? "Not reported" : disk.FirmwareRevision;
        SectorSizeText = FormatSectorSize(disk.LogicalSectorSizeBytes, disk.PhysicalSectorSizeBytes);
        PartitionCountText = disk.PartitionCount == 1 ? "1 partition" : $"{disk.PartitionCount} partitions";

        TemperatureCelsius = disk.TemperatureCelsius;
        TemperatureText = disk.TemperatureCelsius.HasValue ? $"{disk.TemperatureCelsius.Value} °C" : string.Empty;
        HasTemperature = disk.TemperatureCelsius.HasValue;

        SmartPredictFailure = disk.SmartPredictFailure;
        HealthText = disk.HealthDisplayText;
        HasHealthWarning = disk.SmartPredictFailure == true;
        IsHealthOk = disk.SmartPredictFailure == false;

        HasBitLocker = disk.HasBitLockerPartition;
        HasLockedBitLocker = disk.HasLockedBitLockerPartition;
        BitLockerDiskBadgeText = HasLockedBitLocker
            ? "BitLocker Locked"
            : (HasBitLocker
                ? $"BitLocker ({disk.BitLockerPartitionCount})"
                : string.Empty);

        StatusMessage = disk.StatusMessage;
        HasStatusMessage = !string.IsNullOrWhiteSpace(disk.StatusMessage);
        IsAccessible = disk.IsAccessible;
        IsRemovable = disk.IsRemovable;

        AllPartitions = allPartitions;
        VisiblePartitions = new ObservableCollection<PartitionDisplayItem>();
        ApplyPartitionFilter(showSystemPartitions);
    }

    public int DiskNumber { get; }
    public string DiskBadgeText { get; }
    public string Model { get; }
    public string MediaTypeText { get; }
    public string BusTypeText { get; }
    public string PartitionStyleText { get; }
    public string ScopeText { get; }
    public string TotalSizeText { get; }
    public string AllocationSummaryText { get; }
    public double AllocatedPercentage { get; }
    public string SerialNumberText { get; }
    public string FirmwareRevisionText { get; }
    public string SectorSizeText { get; }
    public string PartitionCountText { get; }
    public int? TemperatureCelsius { get; }
    public string TemperatureText { get; }
    public bool HasTemperature { get; }
    public bool? SmartPredictFailure { get; }
    public string HealthText { get; }
    public bool HasHealthWarning { get; }
    public bool IsHealthOk { get; }
    public bool HasBitLocker { get; }
    public bool HasLockedBitLocker { get; }
    public string BitLockerDiskBadgeText { get; }
    public string StatusMessage { get; }
    public bool HasStatusMessage { get; }
    public bool IsAccessible { get; }
    public bool IsRemovable { get; }
    public IReadOnlyList<PartitionDisplayItem> AllPartitions { get; }
    public ObservableCollection<PartitionDisplayItem> VisiblePartitions { get; }

    public BitLockerStatus DiskBitLockerBadgeStatus => HasLockedBitLocker
        ? BitLockerStatus.Locked
        : (HasBitLocker ? BitLockerStatus.Protected : BitLockerStatus.Off);

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public bool HasVisiblePartitions
    {
        get => _hasVisiblePartitions;
        private set => SetProperty(ref _hasVisiblePartitions, value);
    }

    public string EmptyPartitionsMessage
    {
        get => _emptyPartitionsMessage;
        private set => SetProperty(ref _emptyPartitionsMessage, value);
    }

    public void ApplyPartitionFilter(bool showSystemPartitions)
    {
        VisiblePartitions.Clear();
        foreach (var part in AllPartitions)
        {
            if (showSystemPartitions || !part.IsSystemOrUnmounted)
            {
                VisiblePartitions.Add(part);
            }
        }

        HasVisiblePartitions = VisiblePartitions.Count > 0;
        if (!HasVisiblePartitions)
        {
            EmptyPartitionsMessage = AllPartitions.Count == 0
                ? (IsAccessible
                    ? "No partitions found on this disk (unallocated or raw)."
                    : "Run as Administrator to inspect partition layout on this disk.")
                : $"{AllPartitions.Count} system/unmounted partition(s) hidden by filter.";
        }
        else
        {
            EmptyPartitionsMessage = string.Empty;
        }
    }

    public static DiskDisplayItem FromCore(
        StorageDisk disk,
        string? currentSystemDrive,
        bool showSystemPartitions)
    {
        ArgumentNullException.ThrowIfNull(disk);

        var items = disk.Partitions
            .Select(p => PartitionDisplayItem.FromCore(p, currentSystemDrive))
            .ToArray();

        return new DiskDisplayItem(disk, items, showSystemPartitions);
    }

    private static string FormatBusType(StorageBusType bus) => bus switch
    {
        StorageBusType.Nvme => "NVMe",
        StorageBusType.Sata => "SATA",
        StorageBusType.Ata => "ATA",
        StorageBusType.Usb => "USB",
        StorageBusType.Scsi => "SCSI",
        StorageBusType.Raid => "RAID",
        StorageBusType.Virtual => "Virtual",
        _ => "Unknown"
    };

    private static string FormatSectorSize(int? logical, int? physical)
    {
        if (logical.HasValue && physical.HasValue)
        {
            return logical.Value == physical.Value
                ? $"{logical.Value} B"
                : $"{logical.Value} B / {physical.Value} B";
        }

        if (logical.HasValue) return $"{logical.Value} B";
        if (physical.HasValue) return $"{physical.Value} B";
        return "Not reported";
    }
}
