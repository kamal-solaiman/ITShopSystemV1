namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// System firmware boot mode reported by Windows or WinPE.
/// </summary>
public enum FirmwareBootMode
{
    Unknown = 0,
    LegacyBios = 1,
    Uefi = 2
}
