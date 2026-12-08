using System.Buffers.Binary;
using System.Text;

namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Parsed subset of SMBIOS structures (Types 0, 1, 2, and 3) extracted from the raw RSMB firmware table.
/// </summary>
public sealed record SmbiosSnapshot
{
    public bool IsParsed { get; init; }
    public string SmbiosVersion { get; init; } = string.Empty;

    // Type 0: BIOS Information
    public string BiosVendor { get; init; } = string.Empty;
    public string BiosVersion { get; init; } = string.Empty;
    public string BiosReleaseDate { get; init; } = string.Empty;
    public string BiosRomSize { get; init; } = string.Empty;
    public string BiosMajorMinorRelease { get; init; } = string.Empty;
    public string EcFirmwareVersion { get; init; } = string.Empty;

    // Type 1: System Information
    public string SystemManufacturer { get; init; } = string.Empty;
    public string SystemProductName { get; init; } = string.Empty;
    public string SystemVersion { get; init; } = string.Empty;
    public string SystemSerialNumber { get; init; } = string.Empty;
    public string SystemUuid { get; init; } = string.Empty;
    public string SystemSku { get; init; } = string.Empty;
    public string SystemFamily { get; init; } = string.Empty;

    // Type 2: Baseboard Information
    public string BaseBoardManufacturer { get; init; } = string.Empty;
    public string BaseBoardProduct { get; init; } = string.Empty;
    public string BaseBoardVersion { get; init; } = string.Empty;
    public string BaseBoardSerialNumber { get; init; } = string.Empty;
    public string BaseBoardAssetTag { get; init; } = string.Empty;

    // Type 3: System Enclosure / Chassis
    public string ChassisManufacturer { get; init; } = string.Empty;
    public string ChassisType { get; init; } = string.Empty;
    public string ChassisSerialNumber { get; init; } = string.Empty;
    public string ChassisAssetTag { get; init; } = string.Empty;
}

/// <summary>
/// Pure managed, bounds-checked DMTF SMBIOS (RawSMBIOSData / 'RSMB') binary table parser.
/// Requires zero WMI services and is safe for both Standard Windows and WinPE.
/// </summary>
public static class SmbiosTableParser
{
    private const int RawHeaderLength = 8;

    public static SmbiosSnapshot Parse(ReadOnlySpan<byte> rawBuffer)
    {
        if (rawBuffer.Length < RawHeaderLength + 4)
        {
            return new SmbiosSnapshot();
        }

        var major = rawBuffer[1];
        var minor = rawBuffer[2];
        var declaredLength = BinaryPrimitives.ReadUInt32LittleEndian(rawBuffer.Slice(4, 4));
        var tableEnd = (int)Math.Min(rawBuffer.Length, RawHeaderLength + (long)declaredLength);
        if (tableEnd <= RawHeaderLength)
        {
            return new SmbiosSnapshot();
        }

        var smbiosVersion = major > 0 ? $"{major}.{minor}" : string.Empty;
        var uuidIsBigEndian = major > 0 && (major < 2 || (major == 2 && minor < 6));

        var biosVendor = string.Empty;
        var biosVersion = string.Empty;
        var biosReleaseDate = string.Empty;
        var biosRomSize = string.Empty;
        var biosMajorMinor = string.Empty;
        var ecFirmware = string.Empty;

        var sysManufacturer = string.Empty;
        var sysProduct = string.Empty;
        var sysVersion = string.Empty;
        var sysSerial = string.Empty;
        var sysUuid = string.Empty;
        var sysSku = string.Empty;
        var sysFamily = string.Empty;

        var boardManufacturer = string.Empty;
        var boardProduct = string.Empty;
        var boardVersion = string.Empty;
        var boardSerial = string.Empty;
        var boardAssetTag = string.Empty;

        var chassisManufacturer = string.Empty;
        var chassisType = string.Empty;
        var chassisSerial = string.Empty;
        var chassisAssetTag = string.Empty;

        var parsedAny = false;
        var offset = RawHeaderLength;
        var strings = new List<string>(8);

        while (offset + 4 <= tableEnd)
        {
            var type = rawBuffer[offset];
            var formattedLength = rawBuffer[offset + 1];

            if (formattedLength < 4 || offset + formattedLength > tableEnd)
            {
                break;
            }

            strings.Clear();
            var nextOffset = ReadStringTable(rawBuffer, offset + formattedLength, tableEnd, strings);
            parsedAny = true;

            switch (type)
            {
                case 0: // BIOS Information
                    if (string.IsNullOrEmpty(biosVendor) && formattedLength > 0x04)
                        biosVendor = GetString(strings, rawBuffer[offset + 0x04]);
                    if (string.IsNullOrEmpty(biosVersion) && formattedLength > 0x05)
                        biosVersion = GetString(strings, rawBuffer[offset + 0x05]);
                    if (string.IsNullOrEmpty(biosReleaseDate) && formattedLength > 0x08)
                        biosReleaseDate = GetString(strings, rawBuffer[offset + 0x08]);
                    if (string.IsNullOrEmpty(biosRomSize) && formattedLength > 0x09)
                        biosRomSize = DecodeBiosRomSize(rawBuffer, offset, formattedLength);
                    if (string.IsNullOrEmpty(biosMajorMinor) && formattedLength > 0x15)
                    {
                        var bMaj = rawBuffer[offset + 0x14];
                        var bMin = rawBuffer[offset + 0x15];
                        if (bMaj != 0xFF && bMin != 0xFF)
                            biosMajorMinor = $"{bMaj}.{bMin}";
                    }
                    if (string.IsNullOrEmpty(ecFirmware) && formattedLength > 0x17)
                    {
                        var ecMaj = rawBuffer[offset + 0x16];
                        var ecMin = rawBuffer[offset + 0x17];
                        if (ecMaj != 0xFF && ecMin != 0xFF)
                            ecFirmware = $"{ecMaj}.{ecMin}";
                    }
                    break;

                case 1: // System Information
                    if (string.IsNullOrEmpty(sysManufacturer) && formattedLength > 0x04)
                        sysManufacturer = GetString(strings, rawBuffer[offset + 0x04]);
                    if (string.IsNullOrEmpty(sysProduct) && formattedLength > 0x05)
                        sysProduct = GetString(strings, rawBuffer[offset + 0x05]);
                    if (string.IsNullOrEmpty(sysVersion) && formattedLength > 0x06)
                        sysVersion = GetString(strings, rawBuffer[offset + 0x06]);
                    if (string.IsNullOrEmpty(sysSerial) && formattedLength > 0x07)
                        sysSerial = GetString(strings, rawBuffer[offset + 0x07]);
                    if (string.IsNullOrEmpty(sysUuid) && formattedLength >= 0x18)
                        sysUuid = DecodeUuid(rawBuffer.Slice(offset + 0x08, 16), uuidIsBigEndian);
                    if (string.IsNullOrEmpty(sysSku) && formattedLength > 0x19)
                        sysSku = GetString(strings, rawBuffer[offset + 0x19]);
                    if (string.IsNullOrEmpty(sysFamily) && formattedLength > 0x1A)
                        sysFamily = GetString(strings, rawBuffer[offset + 0x1A]);
                    break;

                case 2: // Baseboard (Motherboard) Information
                    if (string.IsNullOrEmpty(boardManufacturer) && formattedLength > 0x04)
                        boardManufacturer = GetString(strings, rawBuffer[offset + 0x04]);
                    if (string.IsNullOrEmpty(boardProduct) && formattedLength > 0x05)
                        boardProduct = GetString(strings, rawBuffer[offset + 0x05]);
                    if (string.IsNullOrEmpty(boardVersion) && formattedLength > 0x06)
                        boardVersion = GetString(strings, rawBuffer[offset + 0x06]);
                    if (string.IsNullOrEmpty(boardSerial) && formattedLength > 0x07)
                        boardSerial = GetString(strings, rawBuffer[offset + 0x07]);
                    if (string.IsNullOrEmpty(boardAssetTag) && formattedLength > 0x08)
                        boardAssetTag = GetString(strings, rawBuffer[offset + 0x08]);
                    break;

                case 3: // System Enclosure or Chassis
                    if (string.IsNullOrEmpty(chassisManufacturer) && formattedLength > 0x04)
                        chassisManufacturer = GetString(strings, rawBuffer[offset + 0x04]);
                    if (string.IsNullOrEmpty(chassisType) && formattedLength > 0x05)
                        chassisType = MapChassisType((byte)(rawBuffer[offset + 0x05] & 0x7F));
                    if (string.IsNullOrEmpty(chassisSerial) && formattedLength > 0x07)
                        chassisSerial = GetString(strings, rawBuffer[offset + 0x07]);
                    if (string.IsNullOrEmpty(chassisAssetTag) && formattedLength > 0x08)
                        chassisAssetTag = GetString(strings, rawBuffer[offset + 0x08]);
                    break;

                case 127: // End-of-Table
                    offset = tableEnd;
                    continue;
            }

            if (nextOffset <= offset)
            {
                break;
            }

            offset = nextOffset;
        }

        return new SmbiosSnapshot
        {
            IsParsed = parsedAny,
            SmbiosVersion = smbiosVersion,
            BiosVendor = biosVendor,
            BiosVersion = biosVersion,
            BiosReleaseDate = biosReleaseDate,
            BiosRomSize = biosRomSize,
            BiosMajorMinorRelease = biosMajorMinor,
            EcFirmwareVersion = ecFirmware,
            SystemManufacturer = sysManufacturer,
            SystemProductName = sysProduct,
            SystemVersion = sysVersion,
            SystemSerialNumber = sysSerial,
            SystemUuid = sysUuid,
            SystemSku = sysSku,
            SystemFamily = sysFamily,
            BaseBoardManufacturer = boardManufacturer,
            BaseBoardProduct = boardProduct,
            BaseBoardVersion = boardVersion,
            BaseBoardSerialNumber = boardSerial,
            BaseBoardAssetTag = boardAssetTag,
            ChassisManufacturer = chassisManufacturer,
            ChassisType = chassisType,
            ChassisSerialNumber = chassisSerial,
            ChassisAssetTag = chassisAssetTag
        };
    }

    private static int ReadStringTable(ReadOnlySpan<byte> data, int start, int tableEnd, List<string> target)
    {
        var cursor = start;

        // Empty string table consists of two consecutive null bytes.
        if (cursor + 1 < tableEnd && data[cursor] == 0 && data[cursor + 1] == 0)
        {
            return cursor + 2;
        }

        while (cursor < tableEnd && data[cursor] != 0)
        {
            var strStart = cursor;
            while (cursor < tableEnd && data[cursor] != 0)
            {
                cursor++;
            }

            var text = Encoding.Latin1.GetString(data.Slice(strStart, cursor - strStart)).Trim();
            target.Add(text);

            if (cursor < tableEnd)
            {
                cursor++; // skip null terminator for this string
            }
        }

        if (cursor < tableEnd && data[cursor] == 0)
        {
            cursor++; // skip extra terminating null byte
        }

        return cursor;
    }

    private static string GetString(List<string> strings, byte oneBasedIndex)
    {
        if (oneBasedIndex == 0 || oneBasedIndex > strings.Count)
        {
            return string.Empty;
        }

        return strings[oneBasedIndex - 1];
    }

    private static string DecodeBiosRomSize(ReadOnlySpan<byte> data, int structStart, int formattedLength)
    {
        var rawSize = data[structStart + 0x09];
        if (rawSize == 0xFF && formattedLength >= 0x1A)
        {
            var extended = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(structStart + 0x18, 2));
            var unit = (extended >> 14) & 0x03;
            var value = extended & 0x3FFF;
            if (value == 0)
            {
                return string.Empty;
            }

            return unit switch
            {
                0 => $"{value} MB",
                1 => $"{value} GB",
                _ => string.Empty
            };
        }

        if (rawSize == 0xFF)
        {
            return "16 MB+";
        }

        var sizeKb = (rawSize + 1) * 64;
        if (sizeKb >= 1024)
        {
            return sizeKb % 1024 == 0
                ? $"{sizeKb / 1024} MB"
                : $"{sizeKb / 1024.0:0.##} MB";
        }

        return $"{sizeKb} KB";
    }

    private static string DecodeUuid(ReadOnlySpan<byte> bytes, bool bigEndian)
    {
        var allZero = true;
        var allFf = true;
        foreach (var b in bytes)
        {
            if (b != 0x00) allZero = false;
            if (b != 0xFF) allFf = false;
        }

        if (allZero || allFf)
        {
            return string.Empty;
        }

        return new Guid(bytes, bigEndian).ToString("D").ToUpperInvariant();
    }

    public static string MapChassisType(byte chassisType) => chassisType switch
    {
        1 => "Other",
        3 => "Desktop",
        4 => "Low Profile Desktop",
        5 => "Pizza Box",
        6 => "Mini Tower",
        7 => "Tower",
        8 => "Portable",
        9 => "Laptop",
        10 => "Notebook",
        11 => "Hand Held",
        12 => "Docking Station",
        13 => "All-in-One",
        14 => "Sub Notebook",
        15 => "Space-Saving Desktop",
        16 => "Lunch Box",
        17 => "Main Server Chassis",
        21 => "Peripheral Chassis",
        22 => "RAID Chassis",
        23 => "Rack Mount Server",
        24 => "Sealed-Case PC",
        30 => "Tablet",
        31 => "Convertible",
        32 => "Detachable",
        33 => "IoT Gateway",
        34 => "Embedded PC",
        35 => "Mini PC",
        36 => "Stick PC",
        _ => string.Empty
    };
}
