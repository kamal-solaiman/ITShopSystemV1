namespace ITShopSystemV1.Modules.Drivers.Interfaces;

/// <summary>
/// Prompts the user to choose a destination file path for saving logs or exports.
/// </summary>
public interface ISaveFilePickerService
{
    string? PickSaveFile(string title, string filter, string defaultFileName);
}
