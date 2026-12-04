namespace ITShopSystemV1.Modules.Drivers.Interfaces;

/// <summary>
/// Opens a directory in the host file manager when available.
/// </summary>
public interface IFolderLauncherService
{
    bool TryOpenFolder(string folderPath, out string? errorMessage);
}
