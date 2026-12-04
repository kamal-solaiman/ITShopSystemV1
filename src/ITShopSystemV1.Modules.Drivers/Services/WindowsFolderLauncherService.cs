using System.Diagnostics;
using System.IO;
using ITShopSystemV1.Modules.Drivers.Interfaces;

namespace ITShopSystemV1.Modules.Drivers.Services;

/// <summary>
/// Opens an existing local folder in Windows Explorer.
/// </summary>
public sealed class WindowsFolderLauncherService : IFolderLauncherService
{
    public bool TryOpenFolder(string folderPath, out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            errorMessage = "Destination folder path is empty.";
            return false;
        }

        if (!Directory.Exists(folderPath))
        {
            errorMessage = $"Folder does not exist yet: {folderPath}";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = folderPath,
                UseShellExecute = true
            });

            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Unable to open folder: {ex.Message}";
            return false;
        }
    }
}
