namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Correlates published INF names (e.g., oem12.inf) with DriverStore package locations for the live Windows OS.
/// Must ONLY be called when scanning the currently running Windows installation.
/// </summary>
public interface IOnlineDriverEnumerator
{
    IReadOnlyDictionary<string, string> GetPublishedInfToDriverStorePaths(
        string windowsDirectory,
        CancellationToken cancellationToken = default);
}
