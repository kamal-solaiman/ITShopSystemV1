using System.IO;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure.Windows;
using Microsoft.Win32;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Resolves genuine hardware/machine model identifiers from SMBIOS/registry metadata
/// without fabricating motherboard names or leaking host hardware into offline backups.
/// </summary>
public sealed class MachineModelResolver : IMachineModelResolver
{
    private static readonly HashSet<string> GenericPlaceholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "",
        "System Product Name",
        "System Manufacturer",
        "System Version",
        "To be filled by O.E.M.",
        "To be filled by OEM",
        "Default string",
        "Not Applicable",
        "Not Specified",
        "None",
        "N/A",
        "SKU",
        "Unknown",
        "O.E.M.",
        "OEM",
        "Base Board Product Name",
        "Base Board Version",
        "Unavailable"
    };

    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private readonly IOfflineRegistryReader _offlineRegistryReader;

    public MachineModelResolver(IOfflineRegistryReader offlineRegistryReader)
    {
        _offlineRegistryReader = offlineRegistryReader ?? throw new ArgumentNullException(nameof(offlineRegistryReader));
    }

    public string ResolveComputerModelFolderName(WindowsInstallation target, string? overrideModel = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideModel))
        {
            return SanitizeFolderName(overrideModel, "Generic_Machine");
        }

        if (target.IsCurrentWindows)
        {
            var onlineModel = TryReadOnlineBiosModel();
            if (!string.IsNullOrWhiteSpace(onlineModel))
            {
                return SanitizeFolderName(onlineModel, "Windows_PC");
            }

            if (!string.IsNullOrWhiteSpace(Environment.MachineName))
            {
                return SanitizeFolderName(Environment.MachineName, "Windows_PC");
            }

            return "Windows_PC";
        }

        // Offline / Manual target: strictly read from the offline SYSTEM hive only.
        var winDir = target.SystemInfo.WindowsDirectory;
        if (!string.IsNullOrWhiteSpace(winDir))
        {
            var systemHive = Path.Combine(winDir, "System32", "Config", "SYSTEM");
            var identity = _offlineRegistryReader.ReadSystemMachineIdentity(systemHive);
            if (identity.HiveParsed)
            {
                var combined = CombineManufacturerAndModel(identity.SystemManufacturer, identity.SystemProductName);
                if (!string.IsNullOrWhiteSpace(combined))
                {
                    return SanitizeFolderName(combined, "Offline_Windows");
                }

                var board = CombineManufacturerAndModel(identity.BaseBoardManufacturer, identity.BaseBoardProduct);
                if (!string.IsNullOrWhiteSpace(board))
                {
                    return SanitizeFolderName(board, "Offline_Windows");
                }

                if (!IsPlaceholder(identity.ComputerName))
                {
                    return SanitizeFolderName(identity.ComputerName, "Offline_Windows");
                }
            }
        }

        return "Offline_Windows";
    }

    private static string TryReadOnlineBiosModel()
    {
        if (!OperatingSystem.IsWindows())
        {
            return string.Empty;
        }

        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var biosKey = hklm.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS", writable: false);
            if (biosKey is null)
            {
                return string.Empty;
            }

            var sysMfg = biosKey.GetValue("SystemManufacturer")?.ToString()?.Trim() ?? string.Empty;
            var sysProd = biosKey.GetValue("SystemProductName")?.ToString()?.Trim() ?? string.Empty;
            var combinedSystem = CombineManufacturerAndModel(sysMfg, sysProd);
            if (!string.IsNullOrWhiteSpace(combinedSystem))
            {
                return combinedSystem;
            }

            var boardMfg = biosKey.GetValue("BaseBoardManufacturer")?.ToString()?.Trim() ?? string.Empty;
            var boardProd = biosKey.GetValue("BaseBoardProduct")?.ToString()?.Trim() ?? string.Empty;
            return CombineManufacturerAndModel(boardMfg, boardProd);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string CombineManufacturerAndModel(string manufacturer, string model)
    {
        var validMfg = !IsPlaceholder(manufacturer) ? manufacturer.Trim() : string.Empty;
        var validModel = !IsPlaceholder(model) ? model.Trim() : string.Empty;

        if (string.IsNullOrWhiteSpace(validModel))
        {
            return string.Empty;
        }

        if (string.IsNullOrWhiteSpace(validMfg) ||
            validModel.StartsWith(validMfg, StringComparison.OrdinalIgnoreCase))
        {
            return validModel;
        }

        return $"{validMfg}_{validModel}";
    }

    private static bool IsPlaceholder(string? value) =>
        string.IsNullOrWhiteSpace(value) || GenericPlaceholders.Contains(value.Trim());

    private static string SanitizeFolderName(string raw, string fallback)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new System.Text.StringBuilder(raw.Length);
        var lastWasUnderscore = false;

        foreach (var ch in raw.Trim())
        {
            if (invalid.Contains(ch) || char.IsWhiteSpace(ch))
            {
                if (!lastWasUnderscore)
                {
                    sb.Append('_');
                    lastWasUnderscore = true;
                }
            }
            else
            {
                sb.Append(ch);
                lastWasUnderscore = ch == '_';
            }
        }

        var cleaned = sb.ToString().Trim('_', '.', ' ');
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return fallback;
        }

        if (ReservedWindowsNames.Contains(cleaned))
        {
            cleaned = $"_{cleaned}";
        }

        return cleaned.Length > 80 ? cleaned[..80].TrimEnd('_', '.', ' ') : cleaned;
    }
}
