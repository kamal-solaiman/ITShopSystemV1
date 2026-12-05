namespace ITShopSystemV1.Modules.Drivers.Interfaces;

public enum ExistingDestinationChoice
{
    Cancel = 0,
    Overwrite = 1,
    SkipExisting = 2
}

/// <summary>
/// Prompts the user for interactive confirmation decisions (e.g., overwriting existing destination packages).
/// </summary>
public interface IUserConfirmationService
{
    ExistingDestinationChoice ConfirmExistingDestination(int conflictCount, string samplePath);
}
