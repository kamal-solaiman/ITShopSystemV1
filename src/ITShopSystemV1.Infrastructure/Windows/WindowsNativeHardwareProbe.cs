using System.Runtime.InteropServices;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using Microsoft.Win32;

namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Zero-WMI Win32/Registry hardware probe compatible with Standard Windows and WinPE.
/// Never requires administrator elevation for SMBIOS, firmware mode, CPU, or RAM inspection.
/// </summary>
public sealed class WindowsNativeHardwareProbe : ISystemHardwareProbe
{
    // 'RSMB' big-endian multi-char Win32 firmware provider signature.
    private const uint FirmwareTableProviderRsmb = 0x52534D42;
    private const uint MaxSmbiosBufferSize = 4 * 1024 * 1024; // 4 MB safety guard

    private readonly IAppLogger _logger;

    public WindowsNativeHardwareProbe(IAppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public byte[]? ReadRawSmbiosTable()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var requiredSize = GetSystemFirmwareTable(FirmwareTableProviderRsmb, 0, null, 0);
            if (requiredSize == 0 || requiredSize > MaxSmbiosBufferSize)
            {
                return null;
            }

            var buffer = new byte[requiredSize];
            var written = GetSystemFirmwareTable(FirmwareTableProviderRsmb, 0, buffer, requiredSize);
            if (written == 0 || written > requiredSize)
            {
                return null;
            }

            return written == requiredSize ? buffer : buffer[..(int)written];
        }
        catch (Exception ex)
        {
            _logger.Warning("GetSystemFirmwareTable(RSMB) failed: {Message}", ex.Message);
            return null;
        }
    }

    public RegistryBiosSnapshot ReadRegistryBiosInfo()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new RegistryBiosSnapshot();
        }

        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS", writable: false);
            if (key is null)
            {
                return new RegistryBiosSnapshot();
            }

            return new RegistryBiosSnapshot
            {
                IsAvailable = true,
                SystemManufacturer = ReadString(key, "SystemManufacturer"),
                SystemProductName = ReadString(key, "SystemProductName"),
                SystemFamily = ReadString(key, "SystemFamily"),
                SystemVersion = ReadString(key, "SystemVersion"),
                SystemSku = ReadString(key, "SystemSKU"),
                BiosVendor = ReadString(key, "BIOSVendor"),
                BiosVersion = ReadString(key, "BIOSVersion"),
                BiosReleaseDate = ReadString(key, "BIOSReleaseDate"),
                BiosMajorMinorRelease = ReadReleasePair(key, "BiosMajorRelease", "BiosMinorRelease"),
                EcFirmwareVersion = ReadReleasePair(key, "ECFirmwareMajorRelease", "ECFirmwareMinorRelease"),
                BaseBoardManufacturer = ReadString(key, "BaseBoardManufacturer"),
                BaseBoardProduct = ReadString(key, "BaseBoardProduct"),
                BaseBoardVersion = ReadString(key, "BaseBoardVersion")
            };
        }
        catch (Exception ex)
        {
            _logger.Warning("Failed reading HKLM\\HARDWARE\\DESCRIPTION\\System\\BIOS: {Message}", ex.Message);
            return new RegistryBiosSnapshot();
        }
    }

    public RegistryOemSupportSnapshot ReadOemSupportInfo()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new RegistryOemSupportSnapshot();
        }

        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation", writable: false);
            if (key is null)
            {
                return new RegistryOemSupportSnapshot();
            }

            return new RegistryOemSupportSnapshot
            {
                Manufacturer = ReadString(key, "Manufacturer"),
                Model = ReadString(key, "Model"),
                SupportPhone = ReadString(key, "SupportPhone"),
                SupportUrl = ReadString(key, "SupportURL"),
                SupportHours = ReadString(key, "SupportHours")
            };
        }
        catch (Exception ex)
        {
            _logger.Debug("Could not read OEMInformation registry key: {Message}", ex.Message);
            return new RegistryOemSupportSnapshot();
        }
    }

    public FirmwareBootMode ReadFirmwareBootMode()
    {
        if (!OperatingSystem.IsWindows())
        {
            return FirmwareBootMode.Unknown;
        }

        try
        {
            if (GetFirmwareType(out var firmwareType))
            {
                return firmwareType switch
                {
                    1 => FirmwareBootMode.LegacyBios,
                    2 => FirmwareBootMode.Uefi,
                    _ => FirmwareBootMode.Unknown
                };
            }
        }
        catch (Exception ex)
        {
            _logger.Debug("GetFirmwareType failed: {Message}", ex.Message);
        }

        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control", writable: false);
            if (key?.GetValue("PEFirmwareType") is int peType)
            {
                return peType switch
                {
                    1 => FirmwareBootMode.LegacyBios,
                    2 => FirmwareBootMode.Uefi,
                    _ => FirmwareBootMode.Unknown
                };
            }
        }
        catch (Exception ex)
        {
            _logger.Debug("PEFirmwareType lookup failed: {Message}", ex.Message);
        }

        return FirmwareBootMode.Unknown;
    }

    public bool? ReadSecureBootEnabled()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", writable: false);
            var raw = key?.GetValue("UEFISecureBootEnabled");
            return raw switch
            {
                int i => i != 0,
                uint u => u != 0,
                _ => null
            };
        }
        catch (Exception ex)
        {
            _logger.Debug("SecureBoot state lookup failed: {Message}", ex.Message);
            return null;
        }
    }

    public (string ProcessorName, int LogicalProcessorCount) ReadProcessorInfo()
    {
        var count = Environment.ProcessorCount;
        if (!OperatingSystem.IsWindows())
        {
            return (string.Empty, count);
        }

        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", writable: false);
            var name = ReadString(key, "ProcessorNameString");
            return (name, count);
        }
        catch (Exception ex)
        {
            _logger.Debug("ProcessorNameString lookup failed: {Message}", ex.Message);
            return (string.Empty, count);
        }
    }

    public (long TotalBytes, long? AvailableBytes) ReadMemoryInfo()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (0, null);
        }

        try
        {
            var status = new MemoryStatusEx
            {
                dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>()
            };

            if (GlobalMemoryStatusEx(ref status))
            {
                var total = status.ullTotalPhys > long.MaxValue ? long.MaxValue : (long)status.ullTotalPhys;
                var avail = status.ullAvailPhys > long.MaxValue ? long.MaxValue : (long)status.ullAvailPhys;
                return (total, avail);
            }
        }
        catch (Exception ex)
        {
            _logger.Debug("GlobalMemoryStatusEx failed: {Message}", ex.Message);
        }

        return (0, null);
    }

    private static string ReadString(RegistryKey? key, string valueName)
    {
        var value = key?.GetValue(valueName);
        return value switch
        {
            string s => s.Trim(),
            string[] arr => string.Join(" ", arr.Where(x => !string.IsNullOrWhiteSpace(x))).Trim(),
            _ => string.Empty
        };
    }

    private static string ReadReleasePair(RegistryKey key, string majorName, string minorName)
    {
        var major = TryReadByteOrInt(key.GetValue(majorName));
        var minor = TryReadByteOrInt(key.GetValue(minorName));
        if (major.HasValue && minor.HasValue && major.Value >= 0 && minor.Value >= 0 &&
            major.Value != 0xFF && minor.Value != 0xFF)
        {
            return $"{major.Value}.{minor.Value}";
        }

        return string.Empty;
    }

    private static int? TryReadByteOrInt(object? value) => value switch
    {
        int i => i,
        uint u => unchecked((int)u),
        byte b => b,
        _ => null
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetSystemFirmwareTable(
        uint firmwareTableProviderSignature,
        uint firmwareTableId,
        [Out] byte[]? pFirmwareTableBuffer,
        uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFirmwareType(out uint firmwareType);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);
}
