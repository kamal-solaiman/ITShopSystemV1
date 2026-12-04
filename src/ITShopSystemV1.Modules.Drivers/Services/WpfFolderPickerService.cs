using System.IO;
using ITShopSystemV1.Modules.Drivers.Interfaces;
using Microsoft.Win32;

namespace ITShopSystemV1.Modules.Drivers.Services;

/// <summary>
/// WPF OpenFolderDialog-based folder selection service.
/// </summary>
public sealed class WpfFolderPickerService : IFolderPickerService
{
    public string? PickFolder(string title, string? initialDirectory = null)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            Multiselect = false
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}
