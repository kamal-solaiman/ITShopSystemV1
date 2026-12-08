using System.Text;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Sanitizes generic OEM placeholder strings and produces vendor-tailored highlights
/// (such as Dell Service Tag / Express Service Code, HP Product Number / System Board ID,
/// and Lenovo MTM / Marketing Model) so technicians see the exact identifiers each vendor uses.
/// </summary>
public static class ManufacturerInfoEnricher
{
    private static readonly HashSet<string> PlaceholderValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "",
        "System Product Name",
        "System Manufacturer",
        "System Version",
        "System Serial Number",
        "System SKUNumber",
        "To be filled by O.E.M.",
        "To be filled by OEM",
        "Filled by OEM",
        "Default string",
        "Not Applicable",
        "Not Specified",
        "Not Available",
        "None",
        "N/A",
        "NA",
        "SKU",
        "Unknown",
        "O.E.M.",
        "OEM",
        "Base Board Product Name",
        "Base Board Version",
        "Base Board Serial Number",
        "Base Board Asset Tag",
        "Chassis Serial Number",
        "Chassis Asset Tag",
        "No Asset Tag",
        "No Asset Information",
        "Asset-1234567890",
        "Type1ProductConfigId",
        "Type2 - Board Manufacturer",
        "Type2 - Board Product Name",
        "Type2 - Board Version",
        "Type2 - Board Serial Number",
        "Type2 - Board Asset Tag",
        "Unavailable",
        "0123456789",
        "123456789",
        "0000000000",
        "FFFFFFFF",
        "INVALID"
    };

    public static string CleanValue(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();
        if (PlaceholderValues.Contains(trimmed))
        {
            return string.Empty;
        }

        // Collapse excessive internal whitespace sometimes present in SMBIOS/BIOS strings.
        if (trimmed.Contains("  ", StringComparison.Ordinal))
        {
            var sb = new StringBuilder(trimmed.Length);
            var previousSpace = false;
            foreach (var ch in trimmed)
            {
                if (char.IsWhiteSpace(ch))
                {
                    if (!previousSpace)
                    {
                        sb.Append(' ');
                        previousSpace = true;
                    }
                }
                else
                {
                    sb.Append(ch);
                    previousSpace = false;
                }
            }

            trimmed = sb.ToString().Trim();
            if (PlaceholderValues.Contains(trimmed))
            {
                return string.Empty;
            }
        }

        return trimmed;
    }

    public static string FirstMeaningful(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            var cleaned = CleanValue(candidate);
            if (!string.IsNullOrEmpty(cleaned))
            {
                return cleaned;
            }
        }

        return string.Empty;
    }

    public static string DetectVendorProfile(string manufacturer, string boardManufacturer)
    {
        var combined = $"{manufacturer} {boardManufacturer}";
        if (ContainsAny(combined, "Dell", "Alienware")) return "Dell";
        if (ContainsAny(combined, "Hewlett-Packard", "Hewlett Packard", "HP Inc", "HPE") ||
            string.Equals(manufacturer.Trim(), "HP", StringComparison.OrdinalIgnoreCase)) return "HP";
        if (ContainsAny(combined, "Lenovo", "IBM")) return "Lenovo";
        if (ContainsAny(combined, "ASUSTeK", "ASUS")) return "ASUS";
        if (ContainsAny(combined, "Acer", "Gateway", "Packard Bell")) return "Acer";
        if (ContainsAny(combined, "Micro-Star", "MSI")) return "MSI";
        if (ContainsAny(combined, "Gigabyte")) return "Gigabyte";
        if (ContainsAny(combined, "ASRock")) return "ASRock";
        if (ContainsAny(combined, "Microsoft")) return "Microsoft";
        if (ContainsAny(combined, "Toshiba", "Dynabook")) return "Dynabook / Toshiba";
        if (ContainsAny(combined, "Samsung")) return "Samsung";
        if (ContainsAny(combined, "Fujitsu")) return "Fujitsu";
        if (ContainsAny(combined, "Apple")) return "Apple";
        if (ContainsAny(combined, "Intel")) return "Intel";
        if (ContainsAny(combined, "Framework")) return "Framework";
        if (ContainsAny(combined, "VMware", "VirtualBox", "innotek", "QEMU", "Xen", "Parallels")) return "Virtual Machine";
        return "Standard OEM";
    }

    /// <summary>
    /// Converts a Dell 5-to-7 character alphanumeric Service Tag (base-36) into a decimal Express Service Code.
    /// Returns empty string when the tag is not a valid Dell Service Tag format.
    /// </summary>
    public static string TryComputeDellExpressServiceCode(string? serviceTag)
    {
        var cleaned = CleanValue(serviceTag).ToUpperInvariant();
        if (cleaned.Length is < 5 or > 7)
        {
            return string.Empty;
        }

        ulong value = 0;
        foreach (var ch in cleaned)
        {
            int digit;
            if (ch is >= '0' and <= '9')
            {
                digit = ch - '0';
            }
            else if (ch is >= 'A' and <= 'Z')
            {
                digit = 10 + (ch - 'A');
            }
            else
            {
                return string.Empty;
            }

            value = (value * 36UL) + (ulong)digit;
        }

        if (value == 0)
        {
            return string.Empty;
        }

        var rawDigits = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (rawDigits.Length == 11)
        {
            return $"{rawDigits[..3]}-{rawDigits[3..6]}-{rawDigits[6..9]}-{rawDigits[9..]}";
        }

        if (rawDigits.Length == 10)
        {
            return $"{rawDigits[..3]}-{rawDigits[3..6]}-{rawDigits[6..]}";
        }

        return rawDigits;
    }

    public static SystemHardwareInfo Enrich(SystemHardwareInfo raw)
    {
        var vendorProfile = DetectVendorProfile(raw.Manufacturer, raw.BaseBoardManufacturer);
        var isDell = string.Equals(vendorProfile, "Dell", StringComparison.Ordinal);
        var isHp = string.Equals(vendorProfile, "HP", StringComparison.Ordinal);
        var isLenovo = string.Equals(vendorProfile, "Lenovo", StringComparison.Ordinal);

        var serialLabel = isDell ? "Service Tag (S/N)" : "Serial Number (S/N)";
        var boardProductLabel = isHp ? "System Board ID (SSID)" : "Board Model";
        var expressCode = isDell ? TryComputeDellExpressServiceCode(raw.SerialNumber) : string.Empty;

        var highlights = new List<HardwareDetailItem>();

        AddItem(highlights, "Manufacturer", raw.Manufacturer, isHighlight: true);

        if (isLenovo)
        {
            if (!string.IsNullOrWhiteSpace(raw.SystemVersion) &&
                !string.Equals(raw.SystemVersion, raw.Model, StringComparison.OrdinalIgnoreCase))
            {
                AddItem(highlights, "Marketing Model", raw.SystemVersion, "SMBIOS System Version", isHighlight: true);
                AddItem(highlights, "Machine Type Model (MTM)", raw.Model, "Used for Lenovo driver lookup", isHighlight: true);
            }
            else
            {
                AddItem(highlights, "Machine Type / Model", raw.Model, isHighlight: true);
            }

            AddItem(highlights, serialLabel, raw.SerialNumber, "Warranty & support identifier", isHighlight: true);
            AddItem(highlights, "System SKU", raw.SystemSku);
            AddItem(highlights, "Product Family", raw.SystemFamily);
        }
        else if (isDell)
        {
            AddItem(highlights, "Model", raw.Model, isHighlight: true);
            AddItem(highlights, serialLabel, raw.SerialNumber, "Primary Dell support key", isHighlight: true);
            if (!string.IsNullOrWhiteSpace(expressCode))
            {
                AddItem(highlights, "Express Service Code", expressCode, "Base-36 decode of Service Tag", isHighlight: true);
            }
            AddItem(highlights, "System SKU", raw.SystemSku, "Dell platform / chassis SKU");
            AddItem(highlights, "Product Family", raw.SystemFamily);
            if (!string.IsNullOrWhiteSpace(raw.SystemVersion) &&
                !string.Equals(raw.SystemVersion, raw.Model, StringComparison.OrdinalIgnoreCase))
            {
                AddItem(highlights, "System Version", raw.SystemVersion);
            }
        }
        else if (isHp)
        {
            AddItem(highlights, "Model", raw.Model, isHighlight: true);
            AddItem(highlights, serialLabel, raw.SerialNumber, "HP warranty & support S/N", isHighlight: true);
            AddItem(highlights, "Product Number (SKU)", raw.SystemSku, "HP P/N for exact config", isHighlight: true);
            AddItem(highlights, "System Board ID (SSID)", raw.BaseBoardProduct, "Used for HP BIOS matching", isHighlight: true);
            AddItem(highlights, "Product Family", raw.SystemFamily);
            if (!string.IsNullOrWhiteSpace(raw.SystemVersion) &&
                !string.Equals(raw.SystemVersion, raw.Model, StringComparison.OrdinalIgnoreCase))
            {
                AddItem(highlights, "Hardware Revision", raw.SystemVersion);
            }
        }
        else
        {
            AddItem(highlights, "Model", raw.Model, isHighlight: true);
            AddItem(highlights, serialLabel, raw.SerialNumber, isHighlight: true);
            AddItem(highlights, "System SKU / P/N", raw.SystemSku);
            AddItem(highlights, "Product Family", raw.SystemFamily);
            if (!string.IsNullOrWhiteSpace(raw.SystemVersion) &&
                !string.Equals(raw.SystemVersion, raw.Model, StringComparison.OrdinalIgnoreCase))
            {
                AddItem(highlights, "System Version", raw.SystemVersion);
            }
        }

        AddItem(highlights, "Asset Tag", raw.AssetTag, "Enterprise inventory tag");
        AddItem(highlights, "Form Factor", raw.ChassisType);
        AddItem(highlights, "System UUID", raw.SystemUuid);

        return raw with
        {
            VendorProfileName = vendorProfile,
            SerialNumberLabel = serialLabel,
            BaseBoardProductLabel = boardProductLabel,
            ExpressServiceCode = expressCode,
            ManufacturerHighlights = highlights
        };
    }

    private static void AddItem(
        List<HardwareDetailItem> list,
        string label,
        string value,
        string note = "",
        bool isHighlight = false)
    {
        list.Add(new HardwareDetailItem
        {
            Label = label,
            Value = string.IsNullOrWhiteSpace(value) ? "Not reported" : value,
            Note = string.IsNullOrWhiteSpace(value) ? string.Empty : note,
            IsHighlight = isHighlight && !string.IsNullOrWhiteSpace(value)
        });
    }

    private static bool ContainsAny(string text, params string[] terms)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var term in terms)
        {
            if (text.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
