using System.Globalization;
using System.Text.RegularExpressions;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Storage;

/// <summary>
/// Parsed status entry from 'manage-bde.exe -status' mapped by drive letter or Volume GUID path.
/// </summary>
public sealed record ManageBdeParsedEntry
{
    public string DriveLetter { get; init; } = string.Empty;
    public string VolumeGuidPath { get; init; } = string.Empty;
    public required BitLockerVolumeInfo Info { get; init; }
}

/// <summary>
/// Pure managed parser for English 'manage-bde.exe -status' stdout output.
/// Safely ignores unrecognized or localized output so callers can fall back cleanly.
/// </summary>
public static partial class ManageBdeOutputParser
{
    [GeneratedRegex(@"^\s*Volume\s+(?:(?<letter>[A-Za-z]:)|(?<guid>\\\\\?\\Volume\{[0-9A-Fa-f\-]+\}\\?))(?:\s|$|\[)", RegexOptions.IgnoreCase)]
    private static partial Regex VolumeHeaderRegex();

    [GeneratedRegex(@"(?<num>\d+(?:[.,]\d+)?)\s*%")]
    private static partial Regex PercentageRegex();

    public static IReadOnlyList<ManageBdeParsedEntry> Parse(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return Array.Empty<ManageBdeParsedEntry>();
        }

        var entries = new List<ManageBdeParsedEntry>();
        var lines = output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        VolumeBuilder? current = null;
        var inKeyProtectors = false;

        foreach (var rawLine in lines)
        {
            var trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                inKeyProtectors = false;
                continue;
            }

            var headerMatch = VolumeHeaderRegex().Match(rawLine);
            if (headerMatch.Success)
            {
                FlushCurrent(current, entries);
                inKeyProtectors = false;

                var letter = headerMatch.Groups["letter"].Success
                    ? headerMatch.Groups["letter"].Value.ToUpperInvariant()
                    : string.Empty;

                var guid = headerMatch.Groups["guid"].Success
                    ? NormalizeGuidPath(headerMatch.Groups["guid"].Value)
                    : string.Empty;

                current = new VolumeBuilder(letter, guid);
                continue;
            }

            if (current is null)
            {
                continue;
            }

            // Skip volume role tags such as "[OS Volume]" or "[Data Volume]".
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                inKeyProtectors = false;
                continue;
            }

            var colonIndex = trimmed.IndexOf(':');
            if (colonIndex > 0)
            {
                inKeyProtectors = false;
                var key = trimmed[..colonIndex].Trim();
                var value = trimmed[(colonIndex + 1)..].Trim();

                if (key.Equals("BitLocker Version", StringComparison.OrdinalIgnoreCase))
                {
                    current.BitLockerVersion = value;
                }
                else if (key.Equals("Conversion Status", StringComparison.OrdinalIgnoreCase))
                {
                    current.ConversionStatus = value;
                }
                else if (key.Equals("Percentage Encrypted", StringComparison.OrdinalIgnoreCase))
                {
                    current.EncryptionPercentage = TryParsePercentage(value);
                }
                else if (key.Equals("Encryption Method", StringComparison.OrdinalIgnoreCase))
                {
                    current.EncryptionMethod = value;
                }
                else if (key.Equals("Protection Status", StringComparison.OrdinalIgnoreCase))
                {
                    current.ProtectionStatus = value;
                }
                else if (key.Equals("Lock Status", StringComparison.OrdinalIgnoreCase))
                {
                    current.LockStatus = value;
                }
                else if (key.Equals("Key Protectors", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        inKeyProtectors = true;
                    }
                    else if (!IsNoneProtector(value))
                    {
                        current.KeyProtectors.Add(value);
                    }
                }
            }
            else if (inKeyProtectors && !IsNoneProtector(trimmed))
            {
                current.KeyProtectors.Add(trimmed);
            }
        }

        FlushCurrent(current, entries);
        return entries;
    }

    private static void FlushCurrent(VolumeBuilder? builder, List<ManageBdeParsedEntry> entries)
    {
        if (builder is null)
        {
            return;
        }

        var status = ClassifyStatus(builder);
        if (status == BitLockerStatus.Unknown &&
            string.IsNullOrWhiteSpace(builder.ConversionStatus) &&
            string.IsNullOrWhiteSpace(builder.ProtectionStatus) &&
            string.IsNullOrWhiteSpace(builder.LockStatus))
        {
            // Unrecognized/localized block; skip so fallback probes can inspect.
            return;
        }

        var info = new BitLockerVolumeInfo
        {
            Status = status,
            EncryptionPercentage = builder.EncryptionPercentage,
            EncryptionMethod = IsNoneValue(builder.EncryptionMethod) ? string.Empty : builder.EncryptionMethod,
            ConversionStatus = builder.ConversionStatus,
            ProtectionStatusText = builder.ProtectionStatus,
            LockStatusText = builder.LockStatus,
            BitLockerVersion = IsNoneValue(builder.BitLockerVersion) ? string.Empty : builder.BitLockerVersion,
            KeyProtectors = builder.KeyProtectors.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            DetectionSource = "manage-bde",
            Details = BuildDetails(status, builder)
        };

        entries.Add(new ManageBdeParsedEntry
        {
            DriveLetter = builder.DriveLetter,
            VolumeGuidPath = builder.VolumeGuidPath,
            Info = info
        });
    }

    private static BitLockerStatus ClassifyStatus(VolumeBuilder b)
    {
        if (b.LockStatus.Equals("Locked", StringComparison.OrdinalIgnoreCase))
        {
            return BitLockerStatus.Locked;
        }

        if (b.ConversionStatus.Contains("Encryption in Progress", StringComparison.OrdinalIgnoreCase) ||
            b.ConversionStatus.Contains("Encryption Paused", StringComparison.OrdinalIgnoreCase))
        {
            return BitLockerStatus.Encrypting;
        }

        if (b.ConversionStatus.Contains("Decryption in Progress", StringComparison.OrdinalIgnoreCase) ||
            b.ConversionStatus.Contains("Decryption Paused", StringComparison.OrdinalIgnoreCase))
        {
            return BitLockerStatus.Decrypting;
        }

        if (b.ConversionStatus.Contains("Fully Decrypted", StringComparison.OrdinalIgnoreCase))
        {
            return BitLockerStatus.Off;
        }

        if (b.ProtectionStatus.Contains("Protection On", StringComparison.OrdinalIgnoreCase))
        {
            return BitLockerStatus.Protected;
        }

        var hasEncryption =
            b.ConversionStatus.Contains("Encrypted", StringComparison.OrdinalIgnoreCase) ||
            (b.EncryptionPercentage.HasValue && b.EncryptionPercentage.Value > 0.0) ||
            (!string.IsNullOrWhiteSpace(b.EncryptionMethod) &&
             !IsNoneValue(b.EncryptionMethod) &&
             !b.EncryptionMethod.Equals("Unknown", StringComparison.OrdinalIgnoreCase));

        if (hasEncryption)
        {
            if (b.ProtectionStatus.Contains("Waiting", StringComparison.OrdinalIgnoreCase) ||
                b.ConversionStatus.Contains("Waiting", StringComparison.OrdinalIgnoreCase))
            {
                return BitLockerStatus.WaitingForActivation;
            }

            if (b.ProtectionStatus.Contains("Protection Off", StringComparison.OrdinalIgnoreCase))
            {
                return b.KeyProtectors.Count > 0
                    ? BitLockerStatus.Suspended
                    : BitLockerStatus.WaitingForActivation;
            }

            return BitLockerStatus.Encrypted;
        }

        if (b.ProtectionStatus.Contains("Protection Off", StringComparison.OrdinalIgnoreCase) &&
            (IsNoneValue(b.BitLockerVersion) || b.EncryptionPercentage == 0.0))
        {
            return BitLockerStatus.Off;
        }

        return BitLockerStatus.Unknown;
    }

    private static string BuildDetails(BitLockerStatus status, VolumeBuilder b) => status switch
    {
        BitLockerStatus.Locked => "Volume is BitLocker-locked; recovery key or password required.",
        BitLockerStatus.Suspended => "Encrypted on disk, but protection is currently suspended.",
        BitLockerStatus.WaitingForActivation => "Pre-encrypted (Device Encryption); waiting for key protector activation.",
        BitLockerStatus.Off => "Fully decrypted (BitLocker off).",
        _ => b.ConversionStatus
    };

    private static double? TryParsePercentage(string raw)
    {
        var match = PercentageRegex().Match(raw);
        if (!match.Success)
        {
            return null;
        }

        var normalized = match.Groups["num"].Value.Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, 0.0, 100.0)
            : null;
    }

    private static bool IsNoneProtector(string value) =>
        value.Equals("None Found", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("None", StringComparison.OrdinalIgnoreCase);

    private static bool IsNoneValue(string value) =>
        string.IsNullOrWhiteSpace(value) ||
        value.Equals("None", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeGuidPath(string guidPath)
    {
        var trimmed = guidPath.Trim();
        return trimmed.EndsWith('\\') ? trimmed : trimmed + "\\";
    }

    private sealed class VolumeBuilder(string driveLetter, string volumeGuidPath)
    {
        public string DriveLetter { get; } = driveLetter;
        public string VolumeGuidPath { get; } = volumeGuidPath;
        public string BitLockerVersion { get; set; } = string.Empty;
        public string ConversionStatus { get; set; } = string.Empty;
        public double? EncryptionPercentage { get; set; }
        public string EncryptionMethod { get; set; } = string.Empty;
        public string ProtectionStatus { get; set; } = string.Empty;
        public string LockStatus { get; set; } = string.Empty;
        public List<string> KeyProtectors { get; } = [];
    }
}
