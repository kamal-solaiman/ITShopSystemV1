namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// Validation outcome for a discovered driver backup directory and its Manifest.json.
/// </summary>
public enum BackupValidationStatus
{
    Valid = 0,
    ValidWithWarnings = 1,
    Invalid = 2,
    MissingManifestFallback = 3
}
