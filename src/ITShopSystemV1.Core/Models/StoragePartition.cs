using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Represents a discovered disk partition or volume in a read-only storage scan.
/// </summary>
public sealed record StoragePartition
{
    public required string Id { get; init; }
    public int? DiskNumber { get; init; }
    public string DiskModel { get; init; } = string.Empty;
    public int? PartitionNumber { get; init; }
    public string DriveLetter { get; init; } = string.Empty;
    public string RootPath { get; init; } = string.Empty;
    public string VolumeLabel { get; init; } = string.Empty;
    public string FileSystem { get; init; } = string.Empty;
    public long TotalSizeBytes { get; init; }
    public long? FreeSpaceBytes { get; init; }
    public long? StartingOffsetBytes { get; init; }
    public string VolumeGuidPath { get; init; } = string.Empty;
    public string VolumeSerialNumber { get; init; } = string.Empty;
    public PartitionTableStyle PartitionStyle { get; init; } = PartitionTableStyle.Unknown;
    public string PartitionTypeName { get; init; } = string.Empty;
    public string GptPartitionName { get; init; } = string.Empty;
    public bool IsActiveBootPartition { get; init; }
    public bool IsSystemOrReserved { get; init; }
    public bool IsRemovable { get; init; }
    public bool IsAccessible { get; init; }
    public string AccessibilityNote { get; init; } = string.Empty;
    public BitLockerVolumeInfo? BitLocker { get; init; }

    public bool HasDriveLetter => !string.IsNullOrWhiteSpace(DriveLetter);
    public bool HasAccessibleFileSystemPath => IsAccessible && !string.IsNullOrWhiteSpace(RootPath);

    public long? UsedSpaceBytes => FreeSpaceBytes.HasValue && TotalSizeBytes > 0
        ? Math.Max(0, TotalSizeBytes - FreeSpaceBytes.Value)
        : null;

    public double? UsedPercentage => UsedSpaceBytes.HasValue && TotalSizeBytes > 0
        ? Math.Clamp((double)UsedSpaceBytes.Value / TotalSizeBytes * 100.0, 0.0, 100.0)
        : null;

    public BitLockerStatus BitLockerStatus => BitLocker?.Status ?? BitLockerStatus.Unknown;
    public bool IsBitLockerActive => BitLocker?.IsEncryptedOrActive ?? false;
    public bool IsBitLockerLocked => BitLocker?.IsLocked ?? false;

    public string DisplayName => BuildDisplayName();

    public override string ToString() => DisplayName;

    private string BuildDisplayName()
    {
        var diskPart = DiskNumber.HasValue ? $"Disk {DiskNumber.Value}" : "Volume";
        var partText = PartitionNumber.HasValue ? $"Partition {PartitionNumber.Value}" : "Unindexed Partition";
        var letterText = HasDriveLetter ? $"({DriveLetter.TrimEnd('\\')})" : "(No Drive Letter)";
        var labelText = !string.IsNullOrWhiteSpace(VolumeLabel) ? $" [{VolumeLabel}]" : string.Empty;
        var fsText = !string.IsNullOrWhiteSpace(FileSystem) ? FileSystem : "Unknown FS";
        var sizeText = TotalSizeBytes > 0 ? FormatSize(TotalSizeBytes) : "Unknown Size";
        var statusSuffix = IsAccessible
            ? (HasDriveLetter ? string.Empty : " — Unmounted Path")
            : $" — {(string.IsNullOrWhiteSpace(AccessibilityNote) ? "Inaccessible" : AccessibilityNote)}";

        return $"{diskPart} — {partText} {letterText}{labelText} — {fsText} — {sizeText}{statusSuffix}";
    }

    public static string FormatSize(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return unit == 0 ? $"{size:0} {units[unit]}" : $"{size:0.##} {units[unit]}";
    }
}
