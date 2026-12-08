using System.Text;
using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Read-only hardware, manufacturer/OEM, BIOS/firmware, baseboard, CPU, and RAM details
/// collected without WMI so inspection works in both Standard Windows and WinPE.
/// </summary>
public sealed record SystemHardwareInfo
{
    private const string NotReported = "Not reported";

    // System & Manufacturer Identity
    public string Manufacturer { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string SystemFamily { get; init; } = string.Empty;
    public string SystemVersion { get; init; } = string.Empty;
    public string SystemSku { get; init; } = string.Empty;
    public string SerialNumber { get; init; } = string.Empty;
    public string AssetTag { get; init; } = string.Empty;
    public string SystemUuid { get; init; } = string.Empty;
    public string ChassisType { get; init; } = string.Empty;
    public string ChassisManufacturer { get; init; } = string.Empty;
    public string ExpressServiceCode { get; init; } = string.Empty;
    public string SerialNumberLabel { get; init; } = "Serial Number";
    public string VendorProfileName { get; init; } = "Standard OEM";

    // BIOS / Firmware
    public string BiosVendor { get; init; } = string.Empty;
    public string BiosVersion { get; init; } = string.Empty;
    public string BiosReleaseDate { get; init; } = string.Empty;
    public string BiosMajorMinorRelease { get; init; } = string.Empty;
    public string EcFirmwareVersion { get; init; } = string.Empty;
    public string BiosRomSize { get; init; } = string.Empty;
    public string SmbiosVersion { get; init; } = string.Empty;
    public FirmwareBootMode BootMode { get; init; } = FirmwareBootMode.Unknown;
    public bool? SecureBootEnabled { get; init; }

    // Motherboard / Baseboard
    public string BaseBoardManufacturer { get; init; } = string.Empty;
    public string BaseBoardProduct { get; init; } = string.Empty;
    public string BaseBoardVersion { get; init; } = string.Empty;
    public string BaseBoardSerialNumber { get; init; } = string.Empty;
    public string BaseBoardAssetTag { get; init; } = string.Empty;
    public string BaseBoardProductLabel { get; init; } = "Board Model";

    // Core Compute Snapshot
    public string ProcessorName { get; init; } = string.Empty;
    public int LogicalProcessorCount { get; init; }
    public long TotalPhysicalMemoryBytes { get; init; }
    public long? AvailablePhysicalMemoryBytes { get; init; }

    // Optional Windows OEM Support Registration
    public string OemSupportPhone { get; init; } = string.Empty;
    public string OemSupportUrl { get; init; } = string.Empty;
    public string OemSupportHours { get; init; } = string.Empty;

    // Vendor-tailored highlights and diagnostics
    public IReadOnlyList<HardwareDetailItem> ManufacturerHighlights { get; init; } = Array.Empty<HardwareDetailItem>();
    public IReadOnlyList<string> DataSources { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    // Friendly Display Properties
    public string DisplayManufacturer => OrDefault(Manufacturer);
    public string DisplayModel => OrDefault(Model);
    public string DisplayBiosVersion => OrDefault(BiosVersion);
    public string DisplayBiosVendor => OrDefault(BiosVendor);
    public string DisplayBiosReleaseDate => OrDefault(BiosReleaseDate);
    public string DisplaySerialNumber => OrDefault(SerialNumber);
    public string DisplaySystemSku => OrDefault(SystemSku);
    public string DisplaySystemFamily => OrDefault(SystemFamily);
    public string DisplaySystemVersion => OrDefault(SystemVersion);
    public string DisplayAssetTag => OrDefault(AssetTag);
    public string DisplaySystemUuid => OrDefault(SystemUuid);
    public string DisplayChassisType => OrDefault(ChassisType);
    public string DisplayEcFirmware => OrDefault(EcFirmwareVersion);
    public string DisplayBiosRomSize => OrDefault(BiosRomSize);
    public string DisplaySmbiosVersion => OrDefault(SmbiosVersion);
    public string DisplayBiosReleaseNumber => OrDefault(BiosMajorMinorRelease);
    public string DisplayBaseBoardManufacturer => OrDefault(BaseBoardManufacturer);
    public string DisplayBaseBoardProduct => OrDefault(BaseBoardProduct);
    public string DisplayBaseBoardVersion => OrDefault(BaseBoardVersion);
    public string DisplayBaseBoardSerial => OrDefault(BaseBoardSerialNumber);

    public string DisplayHeadline => BuildHeadline();

    public string DisplayBootMode => BootMode switch
    {
        FirmwareBootMode.Uefi => "UEFI",
        FirmwareBootMode.LegacyBios => "Legacy BIOS",
        _ => "Unknown"
    };

    public string DisplaySecureBoot => SecureBootEnabled switch
    {
        true => "Enabled",
        false => "Disabled",
        null => BootMode == FirmwareBootMode.LegacyBios ? "Not supported (Legacy)" : "Unavailable"
    };

    public string DisplayProcessor => string.IsNullOrWhiteSpace(ProcessorName)
        ? (LogicalProcessorCount > 0 ? $"{LogicalProcessorCount} Logical Processors" : NotReported)
        : (LogicalProcessorCount > 0 ? $"{ProcessorName} ({LogicalProcessorCount} threads)" : ProcessorName);

    public string DisplayTotalMemory => TotalPhysicalMemoryBytes > 0
        ? StoragePartition.FormatSize(TotalPhysicalMemoryBytes)
        : NotReported;

    public string DisplayMemorySummary
    {
        get
        {
            if (TotalPhysicalMemoryBytes <= 0)
            {
                return NotReported;
            }

            if (!AvailablePhysicalMemoryBytes.HasValue)
            {
                return StoragePartition.FormatSize(TotalPhysicalMemoryBytes);
            }

            var used = Math.Max(0, TotalPhysicalMemoryBytes - AvailablePhysicalMemoryBytes.Value);
            return $"{StoragePartition.FormatSize(TotalPhysicalMemoryBytes)} total • {StoragePartition.FormatSize(used)} used • {StoragePartition.FormatSize(AvailablePhysicalMemoryBytes.Value)} free";
        }
    }

    public double MemoryUsedPercentage
    {
        get
        {
            if (TotalPhysicalMemoryBytes <= 0 || !AvailablePhysicalMemoryBytes.HasValue)
            {
                return 0;
            }

            var used = Math.Max(0, TotalPhysicalMemoryBytes - AvailablePhysicalMemoryBytes.Value);
            return Math.Clamp((double)used / TotalPhysicalMemoryBytes * 100.0, 0.0, 100.0);
        }
    }

    public bool HasOemSupportInfo =>
        !string.IsNullOrWhiteSpace(OemSupportPhone) ||
        !string.IsNullOrWhiteSpace(OemSupportUrl) ||
        !string.IsNullOrWhiteSpace(OemSupportHours);

    public string FormatClipboardSummary()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Device & Manufacturer Summary ===");
        sb.AppendLine($"Manufacturer       : {DisplayManufacturer}");
        sb.AppendLine($"Model              : {DisplayModel}");
        if (!string.IsNullOrWhiteSpace(SystemVersion) &&
            !string.Equals(SystemVersion, Model, StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine($"System Version     : {SystemVersion}");
        }
        if (!string.IsNullOrWhiteSpace(SystemFamily))
        {
            sb.AppendLine($"System Family      : {SystemFamily}");
        }
        sb.AppendLine($"{SerialNumberLabel,-19}: {DisplaySerialNumber}");
        if (!string.IsNullOrWhiteSpace(ExpressServiceCode))
        {
            sb.AppendLine($"Express Svc Code   : {ExpressServiceCode}");
        }
        if (!string.IsNullOrWhiteSpace(SystemSku))
        {
            sb.AppendLine($"System SKU / P/N   : {SystemSku}");
        }
        if (!string.IsNullOrWhiteSpace(AssetTag))
        {
            sb.AppendLine($"Asset Tag          : {AssetTag}");
        }
        if (!string.IsNullOrWhiteSpace(ChassisType))
        {
            sb.AppendLine($"Form Factor        : {ChassisType}");
        }
        if (!string.IsNullOrWhiteSpace(SystemUuid))
        {
            sb.AppendLine($"System UUID        : {SystemUuid}");
        }

        sb.AppendLine();
        sb.AppendLine("=== BIOS & Firmware ===");
        sb.AppendLine($"BIOS Vendor        : {DisplayBiosVendor}");
        sb.AppendLine($"BIOS Version       : {DisplayBiosVersion}");
        sb.AppendLine($"BIOS Release Date  : {DisplayBiosReleaseDate}");
        sb.AppendLine($"Boot Mode          : {DisplayBootMode}");
        sb.AppendLine($"Secure Boot        : {DisplaySecureBoot}");
        if (!string.IsNullOrWhiteSpace(EcFirmwareVersion))
        {
            sb.AppendLine($"EC Firmware        : {EcFirmwareVersion}");
        }
        if (!string.IsNullOrWhiteSpace(BiosRomSize))
        {
            sb.AppendLine($"BIOS ROM Size      : {BiosRomSize}");
        }
        if (!string.IsNullOrWhiteSpace(SmbiosVersion))
        {
            sb.AppendLine($"SMBIOS Version     : {SmbiosVersion}");
        }

        sb.AppendLine();
        sb.AppendLine("=== Motherboard / Baseboard ===");
        sb.AppendLine($"Board Manufacturer : {DisplayBaseBoardManufacturer}");
        sb.AppendLine($"{BaseBoardProductLabel,-19}: {DisplayBaseBoardProduct}");
        if (!string.IsNullOrWhiteSpace(BaseBoardVersion))
        {
            sb.AppendLine($"Board Version      : {BaseBoardVersion}");
        }
        if (!string.IsNullOrWhiteSpace(BaseBoardSerialNumber))
        {
            sb.AppendLine($"Board Serial       : {BaseBoardSerialNumber}");
        }

        sb.AppendLine();
        sb.AppendLine("=== Compute ===");
        sb.AppendLine($"Processor          : {DisplayProcessor}");
        sb.AppendLine($"Memory             : {DisplayMemorySummary}");
        return sb.ToString().TrimEnd();
    }

    private string BuildHeadline()
    {
        var hasMfg = !string.IsNullOrWhiteSpace(Manufacturer);
        var hasModel = !string.IsNullOrWhiteSpace(Model);

        if (hasMfg && hasModel)
        {
            return Model.StartsWith(Manufacturer, StringComparison.OrdinalIgnoreCase)
                ? Model
                : $"{Manufacturer} — {Model}";
        }

        if (hasModel)
        {
            return Model;
        }

        if (hasMfg)
        {
            return Manufacturer;
        }

        return !string.IsNullOrWhiteSpace(BaseBoardProduct)
            ? BaseBoardProduct
            : "System Overview";
    }

    private static string OrDefault(string value) =>
        string.IsNullOrWhiteSpace(value) ? NotReported : value;
}
