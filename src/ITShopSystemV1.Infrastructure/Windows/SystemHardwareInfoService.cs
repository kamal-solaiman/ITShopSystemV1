using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Combines raw SMBIOS firmware tables with Windows BIOS/OEM registry keys and Win32 system calls
/// to deliver accurate, zero-WMI device and manufacturer identity across Windows and WinPE.
/// </summary>
public sealed class SystemHardwareInfoService : ISystemHardwareInfoService
{
    private readonly ISystemHardwareProbe _probe;
    private readonly IAppLogger _logger;

    public SystemHardwareInfoService(ISystemHardwareProbe probe, IAppLogger logger)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<SystemHardwareInfo> GetSystemHardwareInfoAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return GetSystemHardwareInfo();
        }, cancellationToken);
    }

    public SystemHardwareInfo GetSystemHardwareInfo()
    {
        var dataSources = new List<string>();
        var warnings = new List<string>();

        SmbiosSnapshot smbios = new();
        try
        {
            var rawSmbios = _probe.ReadRawSmbiosTable();
            if (rawSmbios is { Length: > 0 })
            {
                smbios = SmbiosTableParser.Parse(rawSmbios);
                if (smbios.IsParsed)
                {
                    dataSources.Add(string.IsNullOrWhiteSpace(smbios.SmbiosVersion)
                        ? "SMBIOS (RSMB)"
                        : $"SMBIOS {smbios.SmbiosVersion} (RSMB)");
                }
            }
            else if (OperatingSystem.IsWindows())
            {
                warnings.Add("SMBIOS firmware table could not be read; using Windows BIOS registry metadata.");
            }
        }
        catch (Exception ex)
        {
            _logger.Warning("Failed parsing SMBIOS firmware table: {Message}", ex.Message);
            warnings.Add($"SMBIOS read warning: {ex.Message}");
        }

        var regBios = _probe.ReadRegistryBiosInfo();
        if (regBios.IsAvailable)
        {
            dataSources.Add("Registry BIOS");
        }

        var oemSupport = _probe.ReadOemSupportInfo();
        var bootMode = _probe.ReadFirmwareBootMode();
        var secureBoot = _probe.ReadSecureBootEnabled();
        var (processorName, logicalProcessors) = _probe.ReadProcessorInfo();
        var (totalMemBytes, availMemBytes) = _probe.ReadMemoryInfo();

        var manufacturer = ManufacturerInfoEnricher.FirstMeaningful(
            smbios.SystemManufacturer,
            regBios.SystemManufacturer,
            oemSupport.Manufacturer,
            smbios.BaseBoardManufacturer,
            regBios.BaseBoardManufacturer);

        var model = ManufacturerInfoEnricher.FirstMeaningful(
            smbios.SystemProductName,
            regBios.SystemProductName,
            oemSupport.Model);

        var systemFamily = ManufacturerInfoEnricher.FirstMeaningful(
            smbios.SystemFamily,
            regBios.SystemFamily);

        var systemVersion = ManufacturerInfoEnricher.FirstMeaningful(
            smbios.SystemVersion,
            regBios.SystemVersion);

        var systemSku = ManufacturerInfoEnricher.FirstMeaningful(
            smbios.SystemSku,
            regBios.SystemSku);

        var serialNumber = ManufacturerInfoEnricher.FirstMeaningful(
            smbios.SystemSerialNumber,
            smbios.ChassisSerialNumber);

        var assetTag = ManufacturerInfoEnricher.FirstMeaningful(
            smbios.ChassisAssetTag,
            smbios.BaseBoardAssetTag);

        var rawInfo = new SystemHardwareInfo
        {
            Manufacturer = manufacturer,
            Model = model,
            SystemFamily = systemFamily,
            SystemVersion = systemVersion,
            SystemSku = systemSku,
            SerialNumber = serialNumber,
            AssetTag = assetTag,
            SystemUuid = ManufacturerInfoEnricher.CleanValue(smbios.SystemUuid),
            ChassisType = ManufacturerInfoEnricher.CleanValue(smbios.ChassisType),
            ChassisManufacturer = ManufacturerInfoEnricher.CleanValue(smbios.ChassisManufacturer),

            BiosVendor = ManufacturerInfoEnricher.FirstMeaningful(smbios.BiosVendor, regBios.BiosVendor),
            BiosVersion = ManufacturerInfoEnricher.FirstMeaningful(smbios.BiosVersion, regBios.BiosVersion),
            BiosReleaseDate = ManufacturerInfoEnricher.FirstMeaningful(smbios.BiosReleaseDate, regBios.BiosReleaseDate),
            BiosMajorMinorRelease = ManufacturerInfoEnricher.FirstMeaningful(smbios.BiosMajorMinorRelease, regBios.BiosMajorMinorRelease),
            EcFirmwareVersion = ManufacturerInfoEnricher.FirstMeaningful(smbios.EcFirmwareVersion, regBios.EcFirmwareVersion),
            BiosRomSize = ManufacturerInfoEnricher.CleanValue(smbios.BiosRomSize),
            SmbiosVersion = ManufacturerInfoEnricher.CleanValue(smbios.SmbiosVersion),
            BootMode = bootMode,
            SecureBootEnabled = secureBoot,

            BaseBoardManufacturer = ManufacturerInfoEnricher.FirstMeaningful(smbios.BaseBoardManufacturer, regBios.BaseBoardManufacturer),
            BaseBoardProduct = ManufacturerInfoEnricher.FirstMeaningful(smbios.BaseBoardProduct, regBios.BaseBoardProduct),
            BaseBoardVersion = ManufacturerInfoEnricher.FirstMeaningful(smbios.BaseBoardVersion, regBios.BaseBoardVersion),
            BaseBoardSerialNumber = ManufacturerInfoEnricher.CleanValue(smbios.BaseBoardSerialNumber),
            BaseBoardAssetTag = ManufacturerInfoEnricher.CleanValue(smbios.BaseBoardAssetTag),

            ProcessorName = ManufacturerInfoEnricher.CleanValue(processorName),
            LogicalProcessorCount = logicalProcessors,
            TotalPhysicalMemoryBytes = totalMemBytes,
            AvailablePhysicalMemoryBytes = availMemBytes,

            OemSupportPhone = ManufacturerInfoEnricher.CleanValue(oemSupport.SupportPhone),
            OemSupportUrl = ManufacturerInfoEnricher.CleanValue(oemSupport.SupportUrl),
            OemSupportHours = ManufacturerInfoEnricher.CleanValue(oemSupport.SupportHours),

            DataSources = dataSources,
            Warnings = warnings
        };

        return ManufacturerInfoEnricher.Enrich(rawInfo);
    }
}
