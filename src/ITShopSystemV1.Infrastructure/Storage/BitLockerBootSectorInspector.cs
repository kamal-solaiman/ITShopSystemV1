using System.Text;

namespace ITShopSystemV1.Infrastructure.Storage;

/// <summary>
/// Result of inspecting the first raw sector (volume boot record) of a partition.
/// </summary>
public enum BootSectorSignatureKind
{
    Unknown = 0,
    BitLockerFve = 1,
    PlainNtfs = 2,
    PlainExFat = 3,
    PlainRefs = 4,
    PlainFat = 5
}

/// <summary>
/// Pure managed inspector for raw volume boot sectors (VBR) to detect BitLocker ('-FVE-FS-')
/// without WMI, Windows Shell, or manage-bde.exe — works in stripped WinPE images and on locked partitions.
/// </summary>
public static class BitLockerBootSectorInspector
{
    private static readonly byte[] FveSignature = "-FVE-FS-"u8.ToArray();
    private static readonly byte[] NtfsSignature = "NTFS    "u8.ToArray();
    private static readonly byte[] ExFatSignature = "EXFAT   "u8.ToArray();
    private static readonly byte[] RefsSignature = "ReFS"u8.ToArray();

    public static BootSectorSignatureKind Inspect(ReadOnlySpan<byte> firstSector)
    {
        if (firstSector.Length < 11)
        {
            return BootSectorSignatureKind.Unknown;
        }

        var oemField = firstSector.Slice(3, 8);

        if (oemField.SequenceEqual(FveSignature))
        {
            return BootSectorSignatureKind.BitLockerFve;
        }

        if (oemField.SequenceEqual(NtfsSignature))
        {
            return BootSectorSignatureKind.PlainNtfs;
        }

        if (oemField.SequenceEqual(ExFatSignature))
        {
            return BootSectorSignatureKind.PlainExFat;
        }

        if (oemField[..4].SequenceEqual(RefsSignature))
        {
            return BootSectorSignatureKind.PlainRefs;
        }

        var oemAscii = Encoding.ASCII.GetString(oemField);
        if (oemAscii.StartsWith("MSDOS5.0", StringComparison.Ordinal) ||
            oemAscii.StartsWith("mkfs.fat", StringComparison.OrdinalIgnoreCase) ||
            oemAscii.StartsWith("FAT", StringComparison.Ordinal))
        {
            return BootSectorSignatureKind.PlainFat;
        }

        // Standard FAT boot sectors also carry "FAT12", "FAT16" at offset 54 or "FAT32" at offset 82.
        // Note: BitLocker To Go on removable FAT uses "MSWIN4.1" at offset 3; only treat MSDOS5.0/non-MSWIN4.1
        // or explicit FAT32 without BitLocker markers when safe.
        if (oemAscii.StartsWith("MSWIN4.1", StringComparison.Ordinal) && firstSector.Length >= 90)
        {
            var fat32Label = Encoding.ASCII.GetString(firstSector.Slice(82, 5));
            var fat16Label = Encoding.ASCII.GetString(firstSector.Slice(54, 5));
            if (fat32Label.StartsWith("FAT32", StringComparison.Ordinal) ||
                fat16Label.StartsWith("FAT16", StringComparison.Ordinal) ||
                fat16Label.StartsWith("FAT12", StringComparison.Ordinal))
            {
                return BootSectorSignatureKind.PlainFat;
            }
        }

        return BootSectorSignatureKind.Unknown;
    }
}
