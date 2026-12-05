using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Storage;

/// <summary>
/// Read-only storage discovery service combining Windows volume enumeration and physical disk layouts.
/// </summary>
public sealed class StorageDiscoveryService : IStorageDiscoveryService
{
    private readonly INativeStorageProbe _probe;
    private readonly IAppLogger _logger;

    public StorageDiscoveryService(INativeStorageProbe probe, IAppLogger logger)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<StorageDiscoveryResult> DiscoverStorageAsync(
        IProgress<WindowsDetectionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => DiscoverInternal(progress, cancellationToken), cancellationToken);
    }

    private StorageDiscoveryResult DiscoverInternal(
        IProgress<WindowsDetectionProgress>? progress,
        CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        var errors = new List<string>();

        try
        {
            progress?.Report(new WindowsDetectionProgress
            {
                Percentage = 10,
                Stage = "Storage Discovery",
                Message = "Enumerating mounted and unlettered Windows volumes..."
            });

            var volumes = _probe.EnumerateVolumes(cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            progress?.Report(new WindowsDetectionProgress
            {
                Percentage = 45,
                Stage = "Storage Discovery",
                Message = $"Querying physical disk layouts for {volumes.Count} volume(s)..."
            });

            var candidateDisks = volumes
                .Where(v => v.DiskNumber.HasValue)
                .Select(v => v.DiskNumber!.Value)
                .Distinct();

            var physicalDisks = _probe.EnumeratePhysicalDisks(candidateDisks, cancellationToken);
            var diskLookup = physicalDisks.ToDictionary(d => d.DiskNumber);

            var partitions = new List<StoragePartition>();
            var matchedKeys = new HashSet<(int DiskNumber, int PartitionNumber)>();

            foreach (var vol in volumes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    NativeDiskSnapshot? parentDisk = null;
                    if (vol.DiskNumber.HasValue)
                    {
                        diskLookup.TryGetValue(vol.DiskNumber.Value, out parentDisk);
                    }

                    var driveMount = vol.MountPaths.FirstOrDefault(p =>
                        p.Length >= 2 && char.IsLetter(p[0]) && p[1] == ':');
                    var fallbackMount = vol.MountPaths.FirstOrDefault();

                    var driveLetter = driveMount is not null
                        ? $"{char.ToUpperInvariant(driveMount[0])}:"
                        : string.Empty;

                    var rootPath = driveMount
                        ?? fallbackMount
                        ?? (vol.IsAccessible ? vol.VolumeGuidPath : string.Empty);

                    var isAccessible = vol.IsAccessible && !string.IsNullOrWhiteSpace(rootPath);
                    var note = vol.AccessibilityNote;
                    if (!isAccessible && string.IsNullOrWhiteSpace(note))
                    {
                        note = "Partition has no accessible filesystem path";
                    }

                    var diskModel = parentDisk?.Model ?? "Unknown Storage Device";
                    var isRemovable = vol.IsRemovable || (parentDisk?.IsRemovable ?? false);

                    if (vol.DiskNumber.HasValue && vol.PartitionNumber.HasValue)
                    {
                        matchedKeys.Add((vol.DiskNumber.Value, vol.PartitionNumber.Value));
                    }

                    var id = vol.DiskNumber.HasValue && vol.PartitionNumber.HasValue
                        ? $"disk{vol.DiskNumber.Value}-part{vol.PartitionNumber.Value}-{vol.VolumeGuidPath}"
                        : $"vol-{vol.VolumeGuidPath}";

                    partitions.Add(new StoragePartition
                    {
                        Id = id,
                        DiskNumber = vol.DiskNumber,
                        DiskModel = diskModel,
                        PartitionNumber = vol.PartitionNumber,
                        DriveLetter = driveLetter,
                        RootPath = rootPath,
                        VolumeLabel = vol.VolumeLabel,
                        FileSystem = vol.FileSystem,
                        TotalSizeBytes = vol.TotalSizeBytes,
                        FreeSpaceBytes = vol.FreeSpaceBytes,
                        VolumeGuidPath = vol.VolumeGuidPath,
                        PartitionStyle = vol.PartitionStyle != Core.Enums.PartitionTableStyle.Unknown
                            ? vol.PartitionStyle
                            : (parentDisk?.PartitionStyle ?? Core.Enums.PartitionTableStyle.Unknown),
                        IsRemovable = isRemovable,
                        IsAccessible = isAccessible,
                        AccessibilityNote = note
                    });
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    var message = $"Error processing volume '{vol.VolumeGuidPath}': {ex.Message}";
                    _logger.Warning(message);
                    warnings.Add(message);
                }
            }

            foreach (var disk in physicalDisks)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!string.IsNullOrWhiteSpace(disk.StatusMessage))
                {
                    warnings.Add($"Disk {disk.DiskNumber}: {disk.StatusMessage}");
                }

                foreach (var layoutPart in disk.Partitions)
                {
                    if (matchedKeys.Contains((disk.DiskNumber, layoutPart.PartitionNumber)))
                    {
                        continue;
                    }

                    partitions.Add(new StoragePartition
                    {
                        Id = $"disk{disk.DiskNumber}-part{layoutPart.PartitionNumber}-unmounted",
                        DiskNumber = disk.DiskNumber,
                        DiskModel = disk.Model,
                        PartitionNumber = layoutPart.PartitionNumber,
                        DriveLetter = string.Empty,
                        RootPath = string.Empty,
                        VolumeLabel = string.Empty,
                        FileSystem = string.Empty,
                        TotalSizeBytes = layoutPart.PartitionLengthBytes,
                        FreeSpaceBytes = null,
                        VolumeGuidPath = string.Empty,
                        PartitionStyle = layoutPart.PartitionStyle,
                        IsRemovable = disk.IsRemovable,
                        IsAccessible = false,
                        AccessibilityNote = "Partition has no accessible filesystem path (unmounted or system-reserved)"
                    });
                }
            }

            var orderedPartitions = partitions
                .OrderBy(p => p.DiskNumber ?? int.MaxValue)
                .ThenBy(p => p.PartitionNumber ?? int.MaxValue)
                .ThenBy(p => p.DriveLetter, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var diskGroups = physicalDisks
                .Select(d => new StorageDisk
                {
                    DiskNumber = d.DiskNumber,
                    Model = d.Model,
                    SerialNumber = d.SerialNumber,
                    BusType = d.BusType,
                    PartitionStyle = d.PartitionStyle,
                    TotalSizeBytes = d.TotalSizeBytes,
                    IsRemovable = d.IsRemovable,
                    IsAccessible = d.IsAccessible,
                    StatusMessage = d.StatusMessage,
                    Partitions = orderedPartitions
                        .Where(p => p.DiskNumber == d.DiskNumber)
                        .ToArray()
                })
                .OrderBy(d => d.DiskNumber)
                .ToArray();

            progress?.Report(new WindowsDetectionProgress
            {
                Percentage = 100,
                Stage = "Storage Discovery",
                Message = $"Discovered {diskGroups.Length} disk(s) and {orderedPartitions.Length} partition(s)."
            });

            _logger.Information("Storage discovery complete: {DiskCount} disk(s), {PartitionCount} partition(s).", diskGroups.Length, orderedPartitions.Length);

            return new StorageDiscoveryResult
            {
                Disks = diskGroups,
                Partitions = orderedPartitions,
                Warnings = warnings,
                Errors = errors,
                WasCancelled = false
            };
        }
        catch (OperationCanceledException)
        {
            _logger.Information("Storage discovery was cancelled.");
            return new StorageDiscoveryResult
            {
                WasCancelled = true,
                Warnings = warnings,
                Errors = errors
            };
        }
        catch (Exception ex)
        {
            var msg = $"Storage discovery failed: {ex.Message}";
            _logger.Error(ex, "Storage discovery failed: {Message}", ex.Message);
            errors.Add(msg);
            return new StorageDiscoveryResult
            {
                Warnings = warnings,
                Errors = errors
            };
        }
    }
}
