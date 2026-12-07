using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Reports which published INF names (for example <c>oem12.inf</c>) are bound to installed devices.
/// </summary>
public interface IInstalledDriverUsageReader
{
    /// <summary>
    /// Lower-case INF file names bound to devices of the running Windows, or null when this cannot be determined.
    /// </summary>
    IReadOnlySet<string>? ReadInfNamesInUse(CancellationToken cancellationToken = default);
}

/// <summary>
/// Pure helpers that turn raw registry <c>InfPath</c> values into a usage set and mark scanned packages.
/// </summary>
public static class DriverUsageAnnotator
{
    public static IReadOnlySet<string> NormalizeInfNames(IEnumerable<string?> rawInfPathValues)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in rawInfPathValues)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            var separator = Math.Max(trimmed.LastIndexOf('\\'), trimmed.LastIndexOf('/'));
            var fileName = separator >= 0 ? trimmed[(separator + 1)..] : trimmed;

            if (fileName.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
            {
                result.Add(fileName.ToLowerInvariant());
            }
        }

        return result;
    }

    /// <summary>
    /// Sets <see cref="DriverPackageInfo.IsInUse"/> on every package. With a null usage set nothing is known,
    /// so the packages are returned unchanged (IsInUse stays null).
    /// </summary>
    public static DriverPackageInfo[] Annotate(
        IReadOnlyList<DriverPackageInfo> packages,
        IReadOnlySet<string>? infNamesInUse)
    {
        if (infNamesInUse is null)
        {
            return packages.ToArray();
        }

        return packages
            .Select(p => p with { IsInUse = infNamesInUse.Contains(GetBoundInfName(p)) })
            .ToArray();
    }

    // Devices record the published name (oemNN.inf) for third-party packages and the original name for inbox ones.
    private static string GetBoundInfName(DriverPackageInfo package)
    {
        var name = !string.IsNullOrWhiteSpace(package.PublishedInfName)
            ? package.PublishedInfName
            : !string.IsNullOrWhiteSpace(package.OriginalInfName) ? package.OriginalInfName : package.InfName;

        return (name ?? string.Empty).Trim().ToLowerInvariant();
    }
}
