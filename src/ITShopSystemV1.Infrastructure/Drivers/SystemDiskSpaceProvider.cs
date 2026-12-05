using System.IO;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Standard DriveInfo-backed implementation of IDiskSpaceProvider.
/// </summary>
public sealed class SystemDiskSpaceProvider : IDiskSpaceProvider
{
    public bool TryGetAvailableFreeSpace(string path, out long availableBytes)
    {
        availableBytes = 0;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var fullPath = Path.GetFullPath(path);
            var root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrWhiteSpace(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return false;
            }

            var driveInfo = new DriveInfo(root);
            if (!driveInfo.IsReady)
            {
                return false;
            }

            availableBytes = driveInfo.AvailableFreeSpace;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
