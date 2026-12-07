using ITShopSystemV1.Core.Interfaces;
using Microsoft.Win32;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Reads <c>HKLM\SYSTEM\CurrentControlSet\Enum\*\*\*\InfPath</c> of the running Windows: every device instance
/// records the INF it is bound to. Disconnected (phantom) devices are included, which can only make the result
/// larger, i.e. more packages are treated as "in use" (the safe direction).
/// </summary>
public sealed class WindowsInstalledDriverUsageReader : IInstalledDriverUsageReader
{
    private readonly IAppLogger _logger;

    public WindowsInstalledDriverUsageReader(IAppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlySet<string>? ReadInfNamesInUse(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using var enumKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum", writable: false);
            if (enumKey is null)
            {
                return null;
            }

            var values = new List<string?>();
            foreach (var enumerator in SafeGetSubKeyNames(enumKey))
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var enumeratorKey = SafeOpen(enumKey, enumerator);
                if (enumeratorKey is null)
                {
                    continue;
                }

                foreach (var device in SafeGetSubKeyNames(enumeratorKey))
                {
                    using var deviceKey = SafeOpen(enumeratorKey, device);
                    if (deviceKey is null)
                    {
                        continue;
                    }

                    foreach (var instance in SafeGetSubKeyNames(deviceKey))
                    {
                        using var instanceKey = SafeOpen(deviceKey, instance);
                        if (instanceKey?.GetValue("InfPath") is string infPath)
                        {
                            values.Add(infPath);
                        }
                    }
                }
            }

            var result = DriverUsageAnnotator.NormalizeInfNames(values);
            _logger.Information("Detected {Count} INF name(s) bound to installed devices.", result.Count);
            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning("Could not determine which driver packages are in use: {Message}", ex.Message);
            return null;
        }
    }

    private static string[] SafeGetSubKeyNames(RegistryKey key)
    {
        try
        {
            return key.GetSubKeyNames();
        }
        catch
        {
            return [];
        }
    }

    private static RegistryKey? SafeOpen(RegistryKey parent, string name)
    {
        try
        {
            return parent.OpenSubKey(name, writable: false);
        }
        catch
        {
            return null;
        }
    }
}
