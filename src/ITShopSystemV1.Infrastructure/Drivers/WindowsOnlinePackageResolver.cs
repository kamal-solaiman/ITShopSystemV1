using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Uses SetupGetInfDriverStoreLocationW on the currently running Windows OS to locate
/// the DriverStore package folder for an INF file.
/// </summary>
public sealed class WindowsOnlinePackageResolver : IOnlinePackageResolver
{
    public bool TryResolveDriverStoreFolder(string infPath, out string packageFolder)
    {
        packageFolder = string.Empty;
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(infPath) || !File.Exists(infPath))
        {
            return false;
        }

        try
        {
            var buffer = new StringBuilder(1024);
            if (SetupGetInfDriverStoreLocationW(
                    infPath,
                    IntPtr.Zero,
                    null,
                    buffer,
                    (uint)buffer.Capacity,
                    out _))
            {
                var resolvedInf = buffer.ToString().Trim();
                var dir = Path.GetDirectoryName(resolvedInf);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    packageFolder = dir;
                    return true;
                }
            }
        }
        catch
        {
            // Return false cleanly if SetupAPI resolution fails.
        }

        return false;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupGetInfDriverStoreLocationW(
        string fileName,
        IntPtr alternatePlatformInfo,
        string? localeName,
        [Out] StringBuilder returnBuffer,
        uint returnBufferSize,
        out uint requiredSize);
}
