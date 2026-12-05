using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Writes and updates Backup_Info/Manifest.json for extracted driver backups.
/// </summary>
public interface IBackupManifestWriter
{
    Task<string> WriteManifestAsync(
        string backupRootDirectory,
        DriverBackupManifest manifest,
        CancellationToken cancellationToken = default);
}
