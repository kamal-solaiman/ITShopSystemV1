using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Rule-based driver classifier combining Windows ClassGuid, INF Class name, Hardware IDs,
/// and device descriptions without relying on package folder names.
/// </summary>
public sealed class DriverClassificationService : IDriverClassifier
{
    private static readonly Dictionary<string, DriverPackageCategory> ClassGuidMap =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["{4d36e968-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Display,
            ["{4d36e96c-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Audio,
            ["{c166523c-fe0c-4a94-a586-f1a80cfbbf3e}"] = DriverPackageCategory.Audio,       // AudioEndpoint
            ["{4d36e972-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Network,
            ["{4d36e973-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Network,     // NetClient
            ["{4d36e974-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Network,     // NetService
            ["{4d36e975-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Network,     // NetTrans
            ["{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}"] = DriverPackageCategory.Bluetooth,
            ["{4d36e967-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Storage,     // DiskDrive
            ["{4d36e96a-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Storage,     // HDC
            ["{4d36e97b-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Storage,     // SCSIAdapter
            ["{4d36e980-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Storage,     // FloppyDisk
            ["{71a27cdd-812a-11d0-bec7-08002be2092f}"] = DriverPackageCategory.Volume,      // Volume
            ["{533c5b84-ec70-11d2-9505-00c04f79deaf}"] = DriverPackageCategory.Volume,      // VolumeSnapshot
            ["{50127dc3-0f36-415e-a6cc-4cb3be910b65}"] = DriverPackageCategory.Processor,   // Processor
            ["{36fc9e60-c465-11cf-8056-444553540000}"] = DriverPackageCategory.USB,
            ["{88bae032-5a81-49f0-bc3d-a4ff138216d6}"] = DriverPackageCategory.USB,         // USBDevice
            ["{745a17a0-74d3-11d0-b6fe-00a0c90f57da}"] = DriverPackageCategory.HID,
            ["{4d36e96b-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Keyboard,
            ["{4d36e96f-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Mouse,
            ["{4d36e979-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Printer,
            ["{1ed2bbf9-11f0-4084-b21f-ad83a8e6dcdc}"] = DriverPackageCategory.Printer,     // PrintQueue
            ["{ca3e7ab9-b4c3-4ae6-8251-579ef933890f}"] = DriverPackageCategory.Camera,
            ["{6bdd1fc6-810f-11d0-bec7-08002be2092f}"] = DriverPackageCategory.Camera,      // Image
            ["{4d36e96e-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.Monitor,
            ["{f2e7dd72-6468-4e36-b6f1-6488f42c1b52}"] = DriverPackageCategory.Firmware,
            ["{4d36e97d-e325-11ce-bfc1-08002be10318}"] = DriverPackageCategory.System
        };

    private static readonly Dictionary<string, DriverPackageCategory> ClassNameMap =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Display"] = DriverPackageCategory.Display,
            ["MEDIA"] = DriverPackageCategory.Audio,
            ["AudioEndpoint"] = DriverPackageCategory.Audio,
            ["Net"] = DriverPackageCategory.Network,
            ["NetTrans"] = DriverPackageCategory.Network,
            ["NetClient"] = DriverPackageCategory.Network,
            ["NetService"] = DriverPackageCategory.Network,
            ["Bluetooth"] = DriverPackageCategory.Bluetooth,
            ["SCSIAdapter"] = DriverPackageCategory.Storage,
            ["DiskDrive"] = DriverPackageCategory.Storage,
            ["HDC"] = DriverPackageCategory.Storage,
            ["Volume"] = DriverPackageCategory.Volume,
            ["VolumeSnapshot"] = DriverPackageCategory.Volume,
            ["Processor"] = DriverPackageCategory.Processor,
            ["USB"] = DriverPackageCategory.USB,
            ["USBDevice"] = DriverPackageCategory.USB,
            ["HIDClass"] = DriverPackageCategory.HID,
            ["Keyboard"] = DriverPackageCategory.Keyboard,
            ["Mouse"] = DriverPackageCategory.Mouse,
            ["Printer"] = DriverPackageCategory.Printer,
            ["PrintQueue"] = DriverPackageCategory.Printer,
            ["Camera"] = DriverPackageCategory.Camera,
            ["Image"] = DriverPackageCategory.Camera,
            ["Monitor"] = DriverPackageCategory.Monitor,
            ["Firmware"] = DriverPackageCategory.Firmware,
            ["System"] = DriverPackageCategory.System
        };

    private static readonly string[] ChipsetKeywords =
    [
        "Chipset",
        "SMBus",
        "PCI Express",
        "LPC",
        "Management Engine",
        "MEI",
        "Serial IO",
        "Platform Controller",
        "AMD PSP",
        "AMD GPIO",
        "Intel(R) GPIO",
        "I2C Controller",
        "SPI Controller",
        "Thermal"
    ];

    public DriverPackageCategory Classify(
        string driverClass,
        string classGuid,
        string driverName,
        string providerName,
        IReadOnlyList<string> hardwareIds)
    {
        var category = DriverPackageCategory.Other;

        var normalizedGuid = NormalizeGuid(classGuid);
        if (!string.IsNullOrWhiteSpace(normalizedGuid) && ClassGuidMap.TryGetValue(normalizedGuid, out var byGuid))
        {
            category = byGuid;
        }
        else if (!string.IsNullOrWhiteSpace(driverClass) && ClassNameMap.TryGetValue(driverClass.Trim(), out var byName))
        {
            category = byName;
        }

        if (category == DriverPackageCategory.HID)
        {
            if (ContainsAny(driverName, "Touchpad", "Trackpad", "Precision Touchpad", "Pointing Device", "Mouse"))
            {
                return DriverPackageCategory.Mouse;
            }

            if (ContainsAny(driverName, "Keyboard", "Keypad"))
            {
                return DriverPackageCategory.Keyboard;
            }
        }
        else if (category == DriverPackageCategory.System)
        {
            if (ContainsAny(driverName, "Volume Snapshot", "Volume Manager") ||
                hardwareIds.Any(h => h.Contains(@"STORAGE\Volume", StringComparison.OrdinalIgnoreCase)))
            {
                return DriverPackageCategory.Volume;
            }

            if (IsChipsetPackage(driverName, providerName, hardwareIds))
            {
                return DriverPackageCategory.Chipset;
            }
        }
        else if (category == DriverPackageCategory.Other)
        {
            if (hardwareIds.Any(h => h.Contains(@"STORAGE\Volume", StringComparison.OrdinalIgnoreCase)) ||
                ContainsAny(driverName, "Volume Manager", "Volume Shadow", "Generic Volume", "Dynamic Volume"))
            {
                return DriverPackageCategory.Volume;
            }

            if (hardwareIds.Any(h =>
                    h.Contains(@"ACPI\GenuineIntel", StringComparison.OrdinalIgnoreCase) ||
                    h.Contains(@"ACPI\AuthenticAMD", StringComparison.OrdinalIgnoreCase) ||
                    h.Contains(@"ACPI\Processor", StringComparison.OrdinalIgnoreCase)) ||
                ContainsAny(driverName, "Processor Driver", "Intel Processor", "AMD Processor"))
            {
                return DriverPackageCategory.Processor;
            }

            if (ContainsAny(driverName, "Touchpad", "Trackpad"))
            {
                return DriverPackageCategory.Mouse;
            }

            if (ContainsAny(driverName, "Bluetooth") ||
                hardwareIds.Any(h => h.Contains("BTHENUM", StringComparison.OrdinalIgnoreCase)))
            {
                return DriverPackageCategory.Bluetooth;
            }

            if (ContainsAny(driverName, "NVMe", "AHCI", "RAID", "Storage Controller"))
            {
                return DriverPackageCategory.Storage;
            }

            if (ContainsAny(driverName, "Ethernet", "Wi-Fi", "Wireless LAN", "Gigabit Network"))
            {
                return DriverPackageCategory.Network;
            }

            if (ContainsAny(driverName, "High Definition Audio", "Audio Controller", "Audio Endpoint"))
            {
                return DriverPackageCategory.Audio;
            }

            if (ContainsAny(driverName, "Graphics Adapter", "Display Adapter", "GeForce", "Radeon"))
            {
                return DriverPackageCategory.Display;
            }

            if (IsChipsetPackage(driverName, providerName, hardwareIds))
            {
                return DriverPackageCategory.Chipset;
            }
        }

        return category;
    }

    private static bool IsChipsetPackage(
        string driverName,
        string providerName,
        IReadOnlyList<string> hardwareIds)
    {
        foreach (var keyword in ChipsetKeywords)
        {
            if (driverName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                providerName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return hardwareIds.Any(h =>
            h.Contains("INTC10", StringComparison.OrdinalIgnoreCase) ||
            h.Contains("AMDI0", StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsAny(string source, params string[] terms) =>
        terms.Any(t => source.Contains(t, StringComparison.OrdinalIgnoreCase));

    private static string NormalizeGuid(string classGuid)
    {
        if (string.IsNullOrWhiteSpace(classGuid))
        {
            return string.Empty;
        }

        var trimmed = classGuid.Trim();
        return trimmed.StartsWith('{') ? trimmed : $"{{{trimmed}}}";
    }
}
