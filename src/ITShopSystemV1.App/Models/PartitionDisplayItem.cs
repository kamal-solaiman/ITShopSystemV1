using System.IO;
using System.Text;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.App.Models;

/// <summary>
/// Presentation model for a single disk partition or volume row on the Home dashboard.
/// Pure CLR with no WPF UI element dependencies so ViewModel tests run headlessly.
/// </summary>
public sealed record PartitionDisplayItem
{
    public required string Id { get; init; }
    public required string LetterText { get; init; }
    public required bool HasDriveLetter { get; init; }
    public required string PartitionIndexText { get; init; }
    public required string TitleText { get; init; }
    public required string TypeAndSerialText { get; init; }
    public required string RoleTag { get; init; }
    public required string FileSystemText { get; init; }
    public required string TotalSizeText { get; init; }
    public required string SpaceBreakdownText { get; init; }
    public required string UsedPercentText { get; init; }
    public required double UsedPercentage { get; init; }
    public required bool HasUsageMetrics { get; init; }
    public required BitLockerStatus BitLockerStatus { get; init; }
    public required string BitLockerBadgeText { get; init; }
    public required string BitLockerDetailsText { get; init; }
    public required string BitLockerTooltip { get; init; }
    public required string AccessBadgeText { get; init; }
    public required string AccessNoteText { get; init; }
    public required string RowTooltip { get; init; }
    public required bool IsAccessible { get; init; }
    public required bool IsSystemOrUnmounted { get; init; }
    public required bool IsBitLockerActive { get; init; }
    public required bool IsBitLockerLocked { get; init; }

    public bool HasRoleTag => !string.IsNullOrWhiteSpace(RoleTag);
    public bool HasBitLockerDetails => !string.IsNullOrWhiteSpace(BitLockerDetailsText);

    public static PartitionDisplayItem FromCore(StoragePartition partition, string? currentSystemDrive = null)
    {
        ArgumentNullException.ThrowIfNull(partition);

        var hasLetter = partition.HasDriveLetter;
        var letterText = hasLetter ? partition.DriveLetter.TrimEnd('\\') : "—";
        var partIndex = partition.PartitionNumber.HasValue ? $"P{partition.PartitionNumber.Value}" : "Vol";

        var normalizedSysDrive = NormalizeDriveLetter(currentSystemDrive);
        var isCurrentOs = hasLetter &&
                          !string.IsNullOrEmpty(normalizedSysDrive) &&
                          string.Equals(letterText, normalizedSysDrive, StringComparison.OrdinalIgnoreCase);

        var roleTag = isCurrentOs
            ? "OS"
            : (partition.IsActiveBootPartition
                ? "Boot"
                : (partition.IsSystemOrReserved ? "System" : string.Empty));

        var titleText = FirstNonEmpty(
            partition.VolumeLabel,
            partition.GptPartitionName,
            partition.PartitionTypeName,
            hasLetter ? $"Local Disk ({letterText})" : "Unnamed Partition");

        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(partition.PartitionTypeName) &&
            !string.Equals(partition.PartitionTypeName, titleText, StringComparison.OrdinalIgnoreCase))
        {
            metaParts.Add(partition.PartitionTypeName);
        }

        if (partition.PartitionStyle != PartitionTableStyle.Unknown)
        {
            metaParts.Add(partition.PartitionStyle.ToString().ToUpperInvariant());
        }

        if (!string.IsNullOrWhiteSpace(partition.VolumeSerialNumber))
        {
            metaParts.Add($"S/N {partition.VolumeSerialNumber}");
        }

        if (partition.IsRemovable)
        {
            metaParts.Add("Removable");
        }

        var bl = partition.BitLocker;
        var blStatus = bl?.Status ?? BitLockerStatus.Unknown;
        var isBlLocked = blStatus == BitLockerStatus.Locked;
        var isBlActive = bl?.IsEncryptedOrActive ?? false;

        var fileSystemText = !string.IsNullOrWhiteSpace(partition.FileSystem)
            ? partition.FileSystem
            : (isBlLocked ? "BitLocker" : (partition.IsAccessible ? "Unknown" : "Unmounted"));

        var totalText = partition.TotalSizeBytes > 0
            ? StoragePartition.FormatSize(partition.TotalSizeBytes)
            : "Unknown";

        var usedBytes = partition.UsedSpaceBytes;
        var usedPct = partition.UsedPercentage;
        var hasUsage = usedBytes.HasValue && partition.FreeSpaceBytes.HasValue && usedPct.HasValue && partition.TotalSizeBytes > 0;

        var spaceBreakdown = hasUsage
            ? $"{StoragePartition.FormatSize(usedBytes!.Value)} used • {StoragePartition.FormatSize(partition.FreeSpaceBytes!.Value)} free"
            : (isBlLocked
                ? "Unlock BitLocker to view free space"
                : (partition.IsAccessible ? "Free space unavailable" : "No mounted filesystem"));

        var usedPctText = hasUsage ? $"{usedPct!.Value:0}%" : string.Empty;

        var blBadgeText = bl?.ShortStatusText ?? "Unknown";
        var blDetails = bl?.SummarySubtitle ?? string.Empty;
        if (string.IsNullOrWhiteSpace(blDetails))
        {
            blDetails = blStatus switch
            {
                BitLockerStatus.Off => "Decrypted",
                BitLockerStatus.NotApplicable => "System partition",
                BitLockerStatus.Locked => "Recovery key required",
                BitLockerStatus.Unknown => "Status unavailable",
                _ => string.Empty
            };
        }

        var accessBadge = isBlLocked
            ? "Locked"
            : (partition.IsAccessible
                ? (hasLetter ? "Mounted" : "GUID Path")
                : "Unmounted");

        var accessNote = isBlLocked
            ? "BitLocker locked"
            : (partition.IsAccessible
                ? (hasLetter ? partition.RootPath : "No drive letter")
                : ShortenAccessNote(partition.AccessibilityNote));

        // Keep encrypted/locked partitions visible even when user hides system/unmounted partitions.
        var isSystemOrUnmounted = !isBlActive && (partition.IsSystemOrReserved || !hasLetter);

        return new PartitionDisplayItem
        {
            Id = partition.Id,
            LetterText = letterText,
            HasDriveLetter = hasLetter,
            PartitionIndexText = partIndex,
            TitleText = titleText,
            TypeAndSerialText = metaParts.Count > 0 ? string.Join(" • ", metaParts) : "Partition",
            RoleTag = roleTag,
            FileSystemText = fileSystemText,
            TotalSizeText = totalText,
            SpaceBreakdownText = spaceBreakdown,
            UsedPercentText = usedPctText,
            UsedPercentage = hasUsage ? usedPct!.Value : 0.0,
            HasUsageMetrics = hasUsage,
            BitLockerStatus = blStatus,
            BitLockerBadgeText = blBadgeText,
            BitLockerDetailsText = blDetails,
            BitLockerTooltip = BuildBitLockerTooltip(bl, blStatus),
            AccessBadgeText = accessBadge,
            AccessNoteText = accessNote,
            RowTooltip = BuildRowTooltip(partition),
            IsAccessible = partition.IsAccessible,
            IsSystemOrUnmounted = isSystemOrUnmounted,
            IsBitLockerActive = isBlActive,
            IsBitLockerLocked = isBlLocked
        };
    }

    private static string BuildBitLockerTooltip(BitLockerVolumeInfo? bl, BitLockerStatus status)
    {
        if (bl is null)
        {
            return "BitLocker status has not been reported for this partition.";
        }

        var sb = new StringBuilder();
        sb.AppendLine($"BitLocker Status: {bl.ShortStatusText} ({status})");
        if (!string.IsNullOrWhiteSpace(bl.ConversionStatus))
            sb.AppendLine($"Conversion: {bl.ConversionStatus}");
        if (bl.EncryptionPercentage.HasValue)
            sb.AppendLine($"Encrypted: {bl.EncryptionPercentage.Value:0.#}%");
        if (!string.IsNullOrWhiteSpace(bl.EncryptionMethod))
            sb.AppendLine($"Cipher: {bl.EncryptionMethod}");
        if (!string.IsNullOrWhiteSpace(bl.ProtectionStatusText))
            sb.AppendLine($"Protection: {bl.ProtectionStatusText}");
        if (!string.IsNullOrWhiteSpace(bl.LockStatusText))
            sb.AppendLine($"Lock: {bl.LockStatusText}");
        if (!string.IsNullOrWhiteSpace(bl.BitLockerVersion))
            sb.AppendLine($"Version: {bl.BitLockerVersion}");
        if (bl.KeyProtectors.Count > 0)
            sb.AppendLine($"Key Protectors: {string.Join(", ", bl.KeyProtectors)}");
        if (!string.IsNullOrWhiteSpace(bl.DetectionSource))
            sb.AppendLine($"Source: {bl.DetectionSource}");
        if (!string.IsNullOrWhiteSpace(bl.Details))
            sb.AppendLine($"Details: {bl.Details}");
        return sb.ToString().TrimEnd();
    }

    private static string BuildRowTooltip(StoragePartition p)
    {
        var sb = new StringBuilder();
        sb.AppendLine(p.DisplayName);
        if (!string.IsNullOrWhiteSpace(p.PartitionTypeName))
            sb.AppendLine($"Partition Type: {p.PartitionTypeName}");
        if (!string.IsNullOrWhiteSpace(p.GptPartitionName))
            sb.AppendLine($"GPT Label: {p.GptPartitionName}");
        if (p.StartingOffsetBytes.HasValue)
            sb.AppendLine($"Starting Offset: {StoragePartition.FormatSize(p.StartingOffsetBytes.Value)} ({p.StartingOffsetBytes.Value:N0} bytes)");
        if (!string.IsNullOrWhiteSpace(p.VolumeGuidPath))
            sb.AppendLine($"Volume GUID: {p.VolumeGuidPath}");
        if (!string.IsNullOrWhiteSpace(p.AccessibilityNote))
            sb.AppendLine($"Note: {p.AccessibilityNote}");
        return sb.ToString().TrimEnd();
    }

    private static string ShortenAccessNote(string note)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            return "Inaccessible";
        }

        if (note.Contains("unmounted or system-reserved", StringComparison.OrdinalIgnoreCase))
        {
            return "System / reserved";
        }

        if (note.Contains("no accessible filesystem path", StringComparison.OrdinalIgnoreCase))
        {
            return "No drive path";
        }

        return note.Length > 34 ? note[..31].TrimEnd() + "..." : note;
    }

    private static string NormalizeDriveLetter(string? root)
    {
        if (string.IsNullOrWhiteSpace(root) || root.Length < 2)
        {
            return string.Empty;
        }

        var pathRoot = Path.GetPathRoot(root);
        if (!string.IsNullOrWhiteSpace(pathRoot) && pathRoot.Length >= 2 && pathRoot[1] == ':')
        {
            return $"{char.ToUpperInvariant(pathRoot[0])}:";
        }

        return char.IsLetter(root[0]) && root[1] == ':'
            ? $"{char.ToUpperInvariant(root[0])}:"
            : string.Empty;
    }

    private static string FirstNonEmpty(params string[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v))
            {
                return v.Trim();
            }
        }

        return string.Empty;
    }
}
