namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// Read-only BitLocker Drive Encryption state detected for a partition or volume.
/// </summary>
public enum BitLockerStatus
{
    Unknown = 0,
    Off = 1,
    Protected = 2,
    Locked = 3,
    Suspended = 4,
    Encrypting = 5,
    Decrypting = 6,
    WaitingForActivation = 7,
    Encrypted = 8,
    NotApplicable = 9
}
