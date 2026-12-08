using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Storage;

/// <summary>
/// Read-only storage discovery service combining Windows volume enumeration, physical disk layouts,
/// and optional zero-WMI BitLocker status probing.
/// </summary>
public sealed class StorageDiscoveryService : IStorageDiscoveryService
{
    private readonly INativeStorageProbe _probe;
    private readonly IAppLogger _logger;
    private readonly IBitLockerProbe? _bitLockerProbe;

    public StorageDiscoveryService(
        INativeStorageProbe probe,
        IAppLogger logger,
        IBitLockerProbe? bitLockerProbe = null)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _bitLockerProbe = bitLockerProbe;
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
                Percentage = 40,
                Stage = "Storage Discovery",
                Message = $"Querying physical disk layouts for {volumes.Count} volume(s)..."
            });

            var candidateDisks = volumes
                .Where(v => v.DiskNumber.HasValue)
                .Select(v => v.DiskNumber!.Value)
                .Distinct();

            var physicalDisks = _probe.EnumeratePhysicalDisks(candidateDisks, cancellationToken);
            var diskLookup = physicalDisks.ToDictionary(d => d.DiskNumber);
            var layoutLookup = new Dictionary<(int DiskNumber, int PartitionNumber), NativeDiskPartitionSnapshot>();
            foreach (var disk in physicalDisks)
            {
                foreach (var layoutPart in disk.Partitions)
                {
                    layoutLookup.TryAdd((disk.DiskNumber, layoutPart.PartitionNumber), layoutPart);
                }
            }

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

                    NativeDiskPartitionSnapshot? matchedLayout = null;
                    if (vol.DiskNumber.HasValue && vol.PartitionNumber.HasValue)
                    {
                        layoutLookup.TryGetValue((vol.DiskNumber.Value, vol.PartitionNumber.Value), out matchedLayout);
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

                    var totalSize = vol.TotalSizeBytes > 0
                        ? vol.TotalSizeBytes
                        : (matchedLayout?.PartitionLengthBytes ?? 0);

                    var startingOffset = vol.StartingOffsetBytes ?? matchedLayout?.StartingOffset;
                    var partitionTypeName = !string.IsNullOrWhiteSpace(vol.PartitionTypeName)
                        ? vol.PartitionTypeName
                        : (matchedLayout?.PartitionTypeName ?? string.Empty);
                    var gptName = !string.IsNullOrWhiteSpace(vol.GptPartitionName)
                        ? vol.GptPartitionName
                        : (matchedLayout?.GptPartitionName ?? string.Empty);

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
                        VolumeSerialNumber = vol.VolumeSerialNumber,
                        TotalSizeBytes = totalSize,
                        FreeSpaceBytes = vol.FreeSpaceBytes,
                        StartingOffsetBytes = startingOffset,
                        VolumeGuidPath = vol.VolumeGuidPath,
                        PartitionStyle = vol.PartitionStyle != Core.Enums.PartitionTableStyle.Unknown
                            ? vol.PartitionStyle
                            : (matchedLayout?.PartitionStyle is { } ls && ls != Core.Enums.PartitionTableStyle.Unknown
                                ? ls
                                : (parentDisk?.PartitionStyle ?? Core.Enums.PartitionTableStyle.Unknown)),
                        PartitionTypeName = partitionTypeName,
                        GptPartitionName = gptName,
                        IsActiveBootPartition = vol.IsActiveBootPartition || (matchedLayout?.IsActiveBootPartition ?? false),
                        IsSystemOrReserved = vol.IsSystemOrReserved || (matchedLayout?.IsSystemOrReserved ?? false),
                        IsRemovable = isRemovable,
                        IsAccessible = isAccessible,
                        AccessibilityNote = note,
                        BitLocker = vol.BitLocker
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
                        StartingOffsetBytes = layoutPart.StartingOffset,
                        VolumeGuidPath = string.Empty,
                        PartitionStyle = layoutPart.PartitionStyle,
                        PartitionTypeName = layoutPart.PartitionTypeName,
                        GptPartitionName = layoutPart.GptPartitionName,
                        IsActiveBootPartition = layoutPart.IsActiveBootPartition,
                        IsSystemOrReserved = layoutPart.IsSystemOrReserved,
                        IsRemovable = disk.IsRemovable,
                        IsAccessible = false,
                        AccessibilityNote = "Partition has no accessible filesystem path (unmounted or system-reserved)"
                    });
                }
            }

            if (_bitLockerProbe is not null && partitions.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new WindowsDetectionProgress
                {
                    Percentage = 75,
                    Stage = "BitLocker Check",
                    Message = $"Inspecting BitLocker encryption status for {partitions.Count} partition(s)..."
                });

                try
                {
                    var bitLockerMap = _bitLockerProbe.ProbePartitions(partitions, physicalDisks, cancellationToken);
                    for (var i = 0; i < partitions.Count; i++)
                    {
                        var part = partitions[i];
                        if (bitLockerMap.TryGetValue(part.Id, out var info))
                        {
                            partitions[i] = part with { BitLocker = info };
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    var message = $"BitLocker status inspection warning: {ex.Message}";
                    _logger.Warning(message);
                    warnings.Add(message);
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
                    FirmwareRevision = d.FirmwareRevision,
                    BusType = d.BusType,
                    MediaType = d.MediaType,
                    PartitionStyle = d.PartitionStyle,
                    TotalSizeBytes = d.TotalSizeBytes,
                    LogicalSectorSizeBytes = d.LogicalSectorSizeBytes,
                    PhysicalSectorSizeBytes = d.PhysicalSectorSizeBytes,
                    SmartPredictFailure = d.SmartPredictFailure,
                    TemperatureCelsius = d.TemperatureCelsius,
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
