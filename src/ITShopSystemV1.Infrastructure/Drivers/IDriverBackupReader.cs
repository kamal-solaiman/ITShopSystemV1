using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Discovers and validates a driver backup folder, reading Backup_Info/Manifest.json
/// or performing safe unverified fallback package discovery when a manifest is missing or corrupt.
/// </summary>
public interface IDriverBackupReader
{
    Task<DriverBackupDiscoveryResult> ReadAndValidateAsync(
        string backupDirectoryPath,
        bool verifySha256 = true,
        CancellationToken cancellationToken = default);
}
