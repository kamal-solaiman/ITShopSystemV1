using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Read-only BitLocker Drive Encryption details for a partition or volume.
/// </summary>
public sealed record BitLockerVolumeInfo
{
    public BitLockerStatus Status { get; init; } = BitLockerStatus.Unknown;
    public double? EncryptionPercentage { get; init; }
    public string EncryptionMethod { get; init; } = string.Empty;
    public string ConversionStatus { get; init; } = string.Empty;
    public string ProtectionStatusText { get; init; } = string.Empty;
    public string LockStatusText { get; init; } = string.Empty;
    public string BitLockerVersion { get; init; } = string.Empty;
    public IReadOnlyList<string> KeyProtectors { get; init; } = Array.Empty<string>();
    public string DetectionSource { get; init; } = string.Empty;
    public string Details { get; init; } = string.Empty;

    public bool IsEncryptedOrActive => Status is
        BitLockerStatus.Protected or
        BitLockerStatus.Locked or
        BitLockerStatus.Suspended or
        BitLockerStatus.Encrypting or
        BitLockerStatus.Decrypting or
        BitLockerStatus.WaitingForActivation or
        BitLockerStatus.Encrypted;

    public bool IsLocked => Status == BitLockerStatus.Locked;

    public string ShortStatusText => Status switch
    {
        BitLockerStatus.Protected => "Protected",
        BitLockerStatus.Locked => "Locked",
        BitLockerStatus.Suspended => "Suspended",
        BitLockerStatus.Encrypting => EncryptionPercentage.HasValue
            ? $"Encrypting {EncryptionPercentage.Value:0}%"
            : "Encrypting",
        BitLockerStatus.Decrypting => EncryptionPercentage.HasValue
            ? $"Decrypting {EncryptionPercentage.Value:0}%"
            : "Decrypting",
        BitLockerStatus.WaitingForActivation => "Waiting Activation",
        BitLockerStatus.Encrypted => "Encrypted",
        BitLockerStatus.Off => "Not Encrypted",
        BitLockerStatus.NotApplicable => "N/A",
        _ => "Unknown"
    };

    public string SummarySubtitle => BuildSummarySubtitle();

    private string BuildSummarySubtitle()
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(EncryptionMethod) &&
            !string.Equals(EncryptionMethod, "None", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(EncryptionMethod);
        }

        if (EncryptionPercentage.HasValue && IsEncryptedOrActive &&
            Status is not (BitLockerStatus.Encrypting or BitLockerStatus.Decrypting))
        {
            parts.Add($"{EncryptionPercentage.Value:0.#}%");
        }

        if (KeyProtectors.Count > 0)
        {
            parts.Add(string.Join(", ", KeyProtectors));
        }

        if (parts.Count == 0 && !string.IsNullOrWhiteSpace(Details))
        {
            return Details;
        }

        if (parts.Count == 0 && !string.IsNullOrWhiteSpace(ConversionStatus))
        {
            return ConversionStatus;
        }

        return string.Join(" • ", parts);
    }
}
