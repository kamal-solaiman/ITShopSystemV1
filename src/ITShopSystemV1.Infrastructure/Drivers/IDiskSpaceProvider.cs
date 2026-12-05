namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Queries available free disk space on a destination path's target volume.
/// </summary>
public interface IDiskSpaceProvider
{
    bool TryGetAvailableFreeSpace(string path, out long availableBytes);
}
