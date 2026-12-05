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
        var mergedManifest = await MergeWithExistingIfPresentAsync(manifestPath, manifest, cancellationToken).ConfigureAwait(false);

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
        }

        File.Move(tempPath, manifestPath, overwrite: true);
        return manifestPath;
    }

    private static async Task<DriverBackupManifest> MergeWithExistingIfPresentAsync(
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

            var mergedById = new Dictionary<string, DriverBackupManifestPackage>(StringComparer.OrdinalIgnoreCase);
            foreach (var prev in existing.Packages)
            {
                mergedById[prev.PackageId] = prev;
            }

            foreach (var updated in current.Packages)
            {
                mergedById[updated.PackageId] = updated;
            }

            var mergedPackages = mergedById.Values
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
            return current;
        }
    }
}
