using ITShopSystemV1.Modules.Drivers.Interfaces;
using Microsoft.Win32;

namespace ITShopSystemV1.Modules.Drivers.Services;

/// <summary>
/// WPF SaveFileDialog-based implementation of <see cref="ISaveFilePickerService"/>.
/// </summary>
public sealed class WpfSaveFilePickerService : ISaveFilePickerService
{
    public string? PickSaveFile(string title, string filter, string defaultFileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = filter,
            FileName = defaultFileName,
            AddExtension = true
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
