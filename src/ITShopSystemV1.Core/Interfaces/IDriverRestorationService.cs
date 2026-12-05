using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Discovers and validates driver backups, evaluates compatibility with a live or offline Windows target,
/// and safely restores eligible driver packages using supported Windows servicing workflows.
/// </summary>
public interface IDriverRestorationService
{
    Task<DriverBackupDiscoveryResult> DiscoverAndValidateBackupAsync(
        string backupDirectoryPath,
        bool verifySha256 = true,
        CancellationToken cancellationToken = default);

    IReadOnlyList<DriverRestorationPackagePreview> EvaluateCompatibility(
        DriverBackupDiscoveryResult backup,
        WindowsInstallation targetWindows,
        IReadOnlyList<DriverPackageInfo>? existingInstalledPackages = null);

    Task<DriverRestorationResult> RestoreDriversAsync(
        DriverRestorationOptions options,
        IProgress<DriverRestorationProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
