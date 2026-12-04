namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// Represents the outcome status of a system, scanning, extraction, or verification operation.
/// </summary>
public enum OperationStatus
{
    Success = 0,
    PartialSuccess = 1,
    Failed = 2,
    Skipped = 3,
    Cancelled = 4,
    VerificationFailed = 5
}
