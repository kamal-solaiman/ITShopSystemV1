namespace ITShopSystemV1.Modules.Drivers.Interfaces;

/// <summary>
/// Abstraction for copying text to the system clipboard.
/// </summary>
public interface IClipboardService
{
    void SetText(string text);
}
