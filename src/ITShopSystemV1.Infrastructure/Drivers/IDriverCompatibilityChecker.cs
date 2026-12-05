using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Evaluates backed-up driver packages against a target live or offline Windows installation.
/// </summary>
public interface IDriverCompatibilityChecker
{
    DriverCompatibilityEvaluation Evaluate(
        BackupDiscoveryPackage package,
        WindowsInstallation targetWindows,
        IReadOnlyList<DriverPackageInfo>? existingInstalledPackages = null);
}
