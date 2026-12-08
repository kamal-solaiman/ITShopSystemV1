using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Registry BIOS values read from HKLM\HARDWARE\DESCRIPTION\System\BIOS.
/// </summary>
public sealed record RegistryBiosSnapshot
{
    public bool IsAvailable { get; init; }
    public string SystemManufacturer { get; init; } = string.Empty;
    public string SystemProductName { get; init; } = string.Empty;
    public string SystemFamily { get; init; } = string.Empty;
    public string SystemVersion { get; init; } = string.Empty;
    public string SystemSku { get; init; } = string.Empty;
    public string BiosVendor { get; init; } = string.Empty;
    public string BiosVersion { get; init; } = string.Empty;
    public string BiosReleaseDate { get; init; } = string.Empty;
    public string BiosMajorMinorRelease { get; init; } = string.Empty;
    public string EcFirmwareVersion { get; init; } = string.Empty;
    public string BaseBoardManufacturer { get; init; } = string.Empty;
    public string BaseBoardProduct { get; init; } = string.Empty;
    public string BaseBoardVersion { get; init; } = string.Empty;
}

/// <summary>
/// Optional OEM support details from HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation.
/// </summary>
public sealed record RegistryOemSupportSnapshot
{
    public string Manufacturer { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string SupportPhone { get; init; } = string.Empty;
    public string SupportUrl { get; init; } = string.Empty;
    public string SupportHours { get; init; } = string.Empty;
}

/// <summary>
/// Abstracts low-level Windows firmware, registry, CPU, and memory reads for testability.
/// </summary>
public interface ISystemHardwareProbe
{
    byte[]? ReadRawSmbiosTable();
    RegistryBiosSnapshot ReadRegistryBiosInfo();
    RegistryOemSupportSnapshot ReadOemSupportInfo();
    FirmwareBootMode ReadFirmwareBootMode();
    bool? ReadSecureBootEnabled();
    (string ProcessorName, int LogicalProcessorCount) ReadProcessorInfo();
    (long TotalBytes, long? AvailableBytes) ReadMemoryInfo();
}
