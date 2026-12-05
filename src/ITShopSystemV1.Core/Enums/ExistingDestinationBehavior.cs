namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// Defines how extraction handles destination package folders or files that already exist.
/// </summary>
public enum ExistingDestinationBehavior
{
    FailIfExists = 0,
    SkipExisting = 1,
    OverwriteExisting = 2
}
