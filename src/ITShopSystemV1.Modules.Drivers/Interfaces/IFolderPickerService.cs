namespace ITShopSystemV1.Modules.Drivers.Interfaces;

/// <summary>
/// Abstraction for prompting the user to select a folder path.
/// </summary>
public interface IFolderPickerService
{
    string? PickFolder(string title, string? initialDirectory = null);
}
