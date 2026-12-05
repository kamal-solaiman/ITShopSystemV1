namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Resolves live Windows DriverStore package folders via SetupAPI for online-only targets.
/// Must never be called for offline Windows installations.
/// </summary>
public interface IOnlinePackageResolver
{
    bool TryResolveDriverStoreFolder(string infPath, out string packageFolder);
}
