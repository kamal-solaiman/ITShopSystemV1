namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// Compatibility classification of a backed-up driver package against a target Windows installation.
/// </summary>
public enum DriverCompatibilityStatus
{
    Compatible = 0,
    CompatibleWithWarnings = 1,
    Incompatible = 2,
    UnknownCompatibility = 3
}
