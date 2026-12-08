using System.Collections.ObjectModel;
using System.Text;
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

        // Compact summary view properties
        CompactDiskLabel = $"Disk {disk.DiskNumber}";
        CompactMediaTypeText = FormatCompactMediaType(disk);
        ShowCompactBusBadge = disk.BusType != StorageBusType.Unknown &&
                              !string.Equals(CompactMediaTypeText, BusTypeText, StringComparison.OrdinalIgnoreCase);
        ShowCompactPartitionStyleBadge = disk.PartitionStyle != PartitionTableStyle.Unknown;
        CompactFileSystemText = FormatCompactFileSystems(disk);
        CompactBitLockerStatus = ResolveCompactBitLockerStatus(disk);
        CompactBitLockerText = FormatCompactBitLockerText(CompactBitLockerStatus);
        (CompactPartitionsText, CompactExtraPartitionsText) = FormatCompactPartitions(disk);
        HasCompactExtraPartitions = !string.IsNullOrWhiteSpace(CompactExtraPartitionsText);
        CompactTooltip = BuildCompactTooltip(disk);

        AllPartitions = allPartitions;
        VisiblePartitions = new ObservableCollection<PartitionDisplayItem>();
        ApplyPartitionFilter(showSystemPartitions);
    }

    public int DiskNumber { get; }
    public string DiskBadgeText { get; }
    public string CompactDiskLabel { get; }
    public string CompactMediaTypeText { get; }
    public bool ShowCompactBusBadge { get; }
    public bool ShowCompactPartitionStyleBadge { get; }
    public string CompactFileSystemText { get; }
    public BitLockerStatus CompactBitLockerStatus { get; }
    public string CompactBitLockerText { get; }
    public string CompactPartitionsText { get; }
    public string CompactExtraPartitionsText { get; }
    public bool HasCompactExtraPartitions { get; }
    public string CompactTooltip { get; }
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

    private static string FormatCompactMediaType(StorageDisk disk)
    {
        if (disk.MediaType == StorageMediaType.NvmeSsd || disk.BusType == StorageBusType.Nvme)
        {
            return "NVMe";
        }

        return disk.MediaType switch
        {
            StorageMediaType.Ssd => "SSD",
            StorageMediaType.Hdd => "HDD",
            StorageMediaType.Removable => "Removable",
            StorageMediaType.Virtual => "Virtual",
            _ => disk.IsRemovable
                ? "Removable"
                : (disk.BusType == StorageBusType.Virtual ? "Virtual" : "Disk")
        };
    }

    private static string FormatCompactFileSystems(StorageDisk disk)
    {
        // Prefer user/data or lettered partitions so an EFI FAT32 partition doesn't clutter an NTFS OS disk.
        var preferredFs = disk.Partitions
            .Where(p => (!p.IsSystemOrReserved || p.HasDriveLetter) && !string.IsNullOrWhiteSpace(p.FileSystem))
            .Select(p => p.FileSystem.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (preferredFs.Length > 0)
        {
            return string.Join("/", preferredFs);
        }

        var allFs = disk.Partitions
            .Where(p => !string.IsNullOrWhiteSpace(p.FileSystem))
            .Select(p => p.FileSystem.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (allFs.Length > 0)
        {
            return string.Join("/", allFs);
        }

        if (disk.HasLockedBitLockerPartition)
        {
            return "BitLocker";
        }

        return disk.Partitions.Count == 0 ? "Unallocated" : "RAW";
    }

    private static BitLockerStatus ResolveCompactBitLockerStatus(StorageDisk disk)
    {
        if (disk.Partitions.Count == 0)
        {
            return BitLockerStatus.NotApplicable;
        }

        if (disk.Partitions.Any(p => p.BitLockerStatus == BitLockerStatus.Locked))
            return BitLockerStatus.Locked;
        if (disk.Partitions.Any(p => p.BitLockerStatus == BitLockerStatus.Protected))
            return BitLockerStatus.Protected;
        if (disk.Partitions.Any(p => p.BitLockerStatus == BitLockerStatus.Suspended))
            return BitLockerStatus.Suspended;
        if (disk.Partitions.Any(p => p.BitLockerStatus == BitLockerStatus.WaitingForActivation))
            return BitLockerStatus.WaitingForActivation;
        if (disk.Partitions.Any(p => p.BitLockerStatus == BitLockerStatus.Encrypting))
            return BitLockerStatus.Encrypting;
        if (disk.Partitions.Any(p => p.BitLockerStatus == BitLockerStatus.Decrypting))
            return BitLockerStatus.Decrypting;
        if (disk.Partitions.Any(p => p.BitLockerStatus == BitLockerStatus.Encrypted))
            return BitLockerStatus.Encrypted;

        var hasOff = disk.Partitions.Any(p => p.BitLockerStatus == BitLockerStatus.Off);
        var hasUnknown = disk.Partitions.Any(p => p.BitLockerStatus == BitLockerStatus.Unknown);

        if (hasOff && !hasUnknown) return BitLockerStatus.Off;
        if (hasUnknown) return BitLockerStatus.Unknown;
        return BitLockerStatus.NotApplicable;
    }

    private static string FormatCompactBitLockerText(BitLockerStatus status) => status switch
    {
        BitLockerStatus.Locked => "BitLocker: Locked",
        BitLockerStatus.Protected => "BitLocker: On",
        BitLockerStatus.Suspended => "BitLocker: Suspended",
        BitLockerStatus.WaitingForActivation => "BitLocker: Waiting",
        BitLockerStatus.Encrypting => "BitLocker: Encrypting",
        BitLockerStatus.Decrypting => "BitLocker: Decrypting",
        BitLockerStatus.Encrypted => "BitLocker: Encrypted",
        BitLockerStatus.Off => "BitLocker: Off",
        BitLockerStatus.NotApplicable => "BitLocker: N/A",
        _ => "BitLocker: ?"
    };

    private static (string Letters, string ExtraNote) FormatCompactPartitions(StorageDisk disk)
    {
        if (disk.Partitions.Count == 0)
        {
            return (disk.IsAccessible ? "No partitions" : "Layout restricted", string.Empty);
        }

        var letters = disk.Partitions
            .Where(p => p.HasDriveLetter)
            .Select(p => p.DriveLetter.TrimEnd('\\', ':').ToUpperInvariant())
            .Where(l => !string.IsNullOrEmpty(l))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var unletteredCount = disk.Partitions.Count(p => !p.HasDriveLetter);

        if (letters.Length > 0)
        {
            var lettersDisplay = string.Join(" / ", letters);
            var lockedUnlettered = disk.Partitions.Count(p => !p.HasDriveLetter && p.IsBitLockerLocked);
            var allUnletteredSystem = disk.Partitions.Where(p => !p.HasDriveLetter).All(p => p.IsSystemOrReserved);
            var extra = lockedUnlettered > 0
                ? $"(+{unletteredCount}, {lockedUnlettered} locked)"
                : (unletteredCount > 0 ? $"(+{unletteredCount} {(allUnletteredSystem ? "sys" : "other")})" : string.Empty);
            return (lettersDisplay, extra);
        }

        var countText = disk.Partitions.Count == 1 ? "1 partition" : $"{disk.Partitions.Count} partitions";
        return disk.HasLockedBitLockerPartition
            ? ($"{countText}", "(locked, no letter)")
            : ($"{countText}", "(no letter)");
    }

    private string BuildCompactTooltip(StorageDisk disk)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Disk {disk.DiskNumber}: {Model}");
        sb.AppendLine($"Type: {MediaTypeText} ({BusTypeText}) • {PartitionStyleText} • {ScopeText}");
        sb.AppendLine($"Capacity: {TotalSizeText} ({AllocationSummaryText})");
        sb.AppendLine($"Serial: {SerialNumberText} • Firmware: {FirmwareRevisionText}");
        sb.AppendLine($"Health: {HealthText}" + (HasTemperature ? $" • Temp: {TemperatureText}" : string.Empty));
        sb.AppendLine($"BitLocker: {CompactBitLockerText}");
        if (disk.Partitions.Count > 0)
        {
            sb.AppendLine("Partitions:");
            foreach (var p in disk.Partitions)
            {
                var letter = p.HasDriveLetter ? p.DriveLetter : "(No Letter)";
                var fs = string.IsNullOrWhiteSpace(p.FileSystem) ? "Unmounted" : p.FileSystem;
                var bl = p.BitLocker?.ShortStatusText ?? "Unknown";
                sb.AppendLine($"  • P{p.PartitionNumber?.ToString() ?? "?"} {letter} — {fs} — {StoragePartition.FormatSize(p.TotalSizeBytes)} — BitLocker: {bl}");
            }
        }
        return sb.ToString().TrimEnd();
    }
}
