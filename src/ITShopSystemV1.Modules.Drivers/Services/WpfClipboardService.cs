using System.Windows;
using ITShopSystemV1.Modules.Drivers.Interfaces;

namespace ITShopSystemV1.Modules.Drivers.Services;

/// <summary>
/// WPF Clipboard implementation of <see cref="IClipboardService"/>.
/// </summary>
public sealed class WpfClipboardService : IClipboardService
{
    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Clipboard.SetText(text);
    }
}
