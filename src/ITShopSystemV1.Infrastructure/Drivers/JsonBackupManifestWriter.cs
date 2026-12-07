using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Persists structured backup metadata and multi-device package relationships into Backup_Info/Manifest.json,
/// preserving existing non-conflicting package records when adding to an existing backup.
/// </summary>
public sealed class JsonBackupManifestWriter : IBackupManifestWriter
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public async Task<string> WriteManifestAsync(
        string backupRootDirectory,
        DriverBackupManifest manifest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var infoDir = Path.Combine(backupRootDirectory, DriverBackupCategoryMapper.BackupInfoFolderName);
        Directory.CreateDirectory(infoDir);

        var manifestPath = Path.Combine(infoDir, DriverBackupCategoryMapper.ManifestFileName);
        var mergedManifest = await MergeWithExistingIfPresentAsync(backupRootDirectory, manifestPath, manifest, cancellationToken).ConfigureAwait(false);

        var tempPath = manifestPath + ".itshop_part";
        await using (var stream = new FileStream(
            tempPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            useAsync: true))
        {
            await JsonSerializer.SerializeAsync(stream, mergedManifest, SerializerOptions, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
        }

        File.Move(tempPath, manifestPath, overwrite: true);
        return manifestPath;
    }

    private static async Task<DriverBackupManifest> MergeWithExistingIfPresentAsync(
        string backupRootDirectory,
        string manifestPath,
        DriverBackupManifest current,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(manifestPath))
        {
            return current;
        }

        try
        {
            DriverBackupManifest? existing;
            await using (var readStream = new FileStream(
                manifestPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            {
                existing = await JsonSerializer.DeserializeAsync<DriverBackupManifest>(
                    readStream,
                    SerializerOptions,
                    cancellationToken).ConfigureAwait(false);
            }

            if (existing is null || existing.Packages.Count == 0)
            {
                return current;
            }

            // Identity = the package folder inside the backup. PackageId is derived from the *source* INF path
            // (including its drive letter, which changes between sessions/WinPE), so it cannot be the merge key.
            var mergedByKey = new Dictionary<string, DriverBackupManifestPackage>(StringComparer.OrdinalIgnoreCase);
            foreach (var prev in existing.Packages)
            {
                // Drop stale entries whose package folder no longer exists in the backup.
                if (!string.IsNullOrWhiteSpace(prev.PackageDirectory) &&
                    !Directory.Exists(Path.Combine(backupRootDirectory, prev.PackageDirectory)))
                {
                    continue;
                }

                mergedByKey[BuildMergeKey(prev)] = prev;
            }

            foreach (var updated in current.Packages)
            {
                mergedByKey[BuildMergeKey(updated)] = updated;
            }

            var mergedPackages = mergedByKey.Values
                .OrderBy(p => p.CategoryFolder, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.OriginalInf, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var categories = mergedPackages
                .GroupBy(p => p.CategoryFolder, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new CategoryExtractionSummary
                {
                    Category = Enum.TryParse<Core.Enums.DriverPackageCategory>(g.First().Category, true, out var cat)
                        ? cat
                        : Core.Enums.DriverPackageCategory.Other,
                    CategoryFolder = g.Key,
                    PackageCount = g.Count()
                })
                .ToArray();

            return current with
            {
                UniquePackagesCount = mergedPackages.Length,
                AssociatedDevicesCount = mergedPackages.Sum(p => Math.Max(1, p.AssociatedDeviceDescriptions.Count)),
                CategoriesCount = categories.Length,
                Categories = categories,
                Packages = mergedPackages
            };
        }
        catch
        {
            // Never silently destroy an unreadable manifest: keep a copy before it gets replaced.
            TryBackupUnreadableManifest(manifestPath);
            return current;
        }
    }

    private static string BuildMergeKey(DriverBackupManifestPackage package)
    {
        var directory = (package.PackageDirectory ?? string.Empty)
            .Replace('/', '\\')
            .Trim()
            .TrimEnd('\\');

        return !string.IsNullOrWhiteSpace(directory)
            ? $"dir:{directory}"
            : $"id:{package.PackageId}";
    }

    private static void TryBackupUnreadableManifest(string manifestPath)
    {
        try
        {
            var backupPath = $"{manifestPath}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}.bak";
            File.Copy(manifestPath, backupPath, overwrite: false);
        }
        catch
        {
            // Best effort only.
        }
    }
}
