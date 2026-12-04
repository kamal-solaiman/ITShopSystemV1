namespace ITShopSystemV1.Modules.Drivers.Models;

/// <summary>
/// Selects whether driver inspection targets the running Windows OS or an offline Windows volume.
/// </summary>
public enum DriverScanMode
{
    CurrentWindows = 0,
    OfflineWindows = 1
}
