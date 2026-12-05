using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ITShopSystemV1.Core.Interfaces;
using Microsoft.Win32;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Live Windows SetupAPI + read-only DriverDatabase enumerator correlating oem*.inf to DriverStore locations.
/// Never used for offline Windows installations.
/// </summary>
public sealed class WindowsOnlineDriverEnumerator : IOnlineDriverEnumerator
{
    private readonly IAppLogger _logger;

    public WindowsOnlineDriverEnumerator(IAppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyDictionary<string, string> GetPublishedInfToDriverStorePaths(
        string windowsDirectory,
        CancellationToken cancellationToken = default)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(windowsDirectory))
        {
            return map;
        }

        // 1. Live HKLM\SYSTEM\DriverDatabase\DriverInfFiles (fast, read-only)
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var driverInfKey = hklm.OpenSubKey(@"SYSTEM\DriverDatabase\DriverInfFiles", writable: false);
            if (driverInfKey is not null)
            {
                var repoRoot = Path.Combine(windowsDirectory, "System32", "DriverStore", "FileRepository");
                foreach (var infName in driverInfKey.GetSubKeyNames())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!infName.StartsWith("oem", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    using var sub = driverInfKey.OpenSubKey(infName, writable: false);
                    var pkgFolder = sub?.GetValue(null)?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(pkgFolder))
                    {
                        map[infName] = Path.Combine(repoRoot, pkgFolder);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning("Failed reading live DriverDatabase\\DriverInfFiles: {Message}", ex.Message);
        }

        // 2. SetupGetInfDriverStoreLocationW for oem*.inf files in <Windows>\INF (fills any gaps / exact INF path)
        try
        {
            var infDir = Path.Combine(windowsDirectory, "INF");
            if (Directory.Exists(infDir))
            {
                var buffer = new StringBuilder(1024);
                foreach (var oemInfPath in Directory.EnumerateFiles(infDir, "oem*.inf", SearchOption.TopDirectoryOnly))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    buffer.Clear();
                    if (SetupGetInfDriverStoreLocationW(
                            oemInfPath,
                            IntPtr.Zero,
                            null,
                            buffer,
                            (uint)buffer.Capacity,
                            out _))
                    {
                        var storeInfPath = buffer.ToString().Trim();
                        if (!string.IsNullOrWhiteSpace(storeInfPath))
                        {
                            map[Path.GetFileName(oemInfPath)] = storeInfPath;
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning("Failed querying SetupGetInfDriverStoreLocationW: {Message}", ex.Message);
        }

        return map;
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
