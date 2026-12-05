using System.IO;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure.Storage;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class StorageDiscoveryServiceTests
{
    private sealed class CapturingLogger : IAppLogger
    {
        public List<string> Messages { get; } = [];
        public void Debug(string messageTemplate, params object?[] propertyValues) => Messages.Add(messageTemplate);
        public void Information(string messageTemplate, params object?[] propertyValues) => Messages.Add(messageTemplate);
        public void Warning(string messageTemplate, params object?[] propertyValues) => Messages.Add(messageTemplate);
        public void Error(string messageTemplate, params object?[] propertyValues) => Messages.Add(messageTemplate);
        public void Error(Exception? exception, string messageTemplate, params object?[] propertyValues) => Messages.Add(messageTemplate);
        public void Fatal(Exception? exception, string messageTemplate, params object?[] propertyValues) => Messages.Add(messageTemplate);
    }

    private sealed class StubNativeStorageProbe(
        IReadOnlyList<NativeVolumeSnapshot> volumes,
        IReadOnlyList<NativeDiskSnapshot> disks) : INativeStorageProbe
    {
        public IReadOnlyList<NativeVolumeSnapshot> EnumerateVolumes(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return volumes;
        }

        public IReadOnlyList<NativeDiskSnapshot> EnumeratePhysicalDisks(
            IEnumerable<int> candidateDiskNumbers,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return disks;
        }
    }

    [Fact]
    public async Task DiscoverStorageAsync_HandlesMultipleDisksRemovableDrivesUnletteredDisconnectedAndInaccessiblePartitions()
    {
        var volumes = new List<NativeVolumeSnapshot>
        {
            new()
            {
                VolumeGuidPath = @"\\?\Volume{11111111-1111-1111-1111-111111111111}\",
                MountPaths = [@"C:\"],
                VolumeLabel = "Windows",
                FileSystem = "NTFS",
                TotalSizeBytes = 128_000_000_000,
                FreeSpaceBytes = 64_000_000_000,
                DiskNumber = 0,
                PartitionNumber = 2,
                PartitionStyle = PartitionTableStyle.Gpt,
                IsAccessible = true
            },
            new()
            {
                VolumeGuidPath = @"\\?\Volume{22222222-2222-2222-2222-222222222222}\",
                MountPaths = Array.Empty<string>(), // Scenario 6: Unlettered partition accessible via Volume GUID
                VolumeLabel = "OfflineWin",
                FileSystem = "NTFS",
                TotalSizeBytes = 256_000_000_000,
                FreeSpaceBytes = 150_000_000_000,
                DiskNumber = 1,
                PartitionNumber = 1,
                PartitionStyle = PartitionTableStyle.Gpt,
                IsAccessible = true,
                AccessibilityNote = "No drive letter assigned (accessible via Volume GUID)"
            },
            new()
            {
                VolumeGuidPath = @"\\?\Volume{33333333-3333-3333-3333-333333333333}\",
                MountPaths = [@"E:\"],
                VolumeLabel = "USB_RESCUE",
                FileSystem = "exFAT",
                TotalSizeBytes = 32_000_000_000,
                FreeSpaceBytes = 20_000_000_000,
                DiskNumber = 2,
                PartitionNumber = 1,
                PartitionStyle = PartitionTableStyle.Mbr,
                IsRemovable = true,
                IsAccessible = true
            },
            new()
            {
                // Scenario 7 & 11: Inaccessible / disconnected device volume handled without crashing
                VolumeGuidPath = @"\\?\Volume{44444444-4444-4444-4444-444444444444}\",
                MountPaths = Array.Empty<string>(),
                DiskNumber = 1,
                PartitionNumber = 2,
                IsAccessible = false,
                AccessibilityNote = "Device is not ready"
            }
        };

        var disks = new List<NativeDiskSnapshot>
        {
            new()
            {
                DiskNumber = 0,
                Model = "Samsung NVMe SSD 980",
                BusType = StorageBusType.Nvme,
                PartitionStyle = PartitionTableStyle.Gpt,
                TotalSizeBytes = 256_000_000_000,
                IsAccessible = true,
                Partitions =
                [
                    new NativeDiskPartitionSnapshot { DiskNumber = 0, PartitionNumber = 1, PartitionLengthBytes = 104_857_600, PartitionStyle = PartitionTableStyle.Gpt },
                    new NativeDiskPartitionSnapshot { DiskNumber = 0, PartitionNumber = 2, PartitionLengthBytes = 128_000_000_000, PartitionStyle = PartitionTableStyle.Gpt }
                ]
            },
            new()
            {
                DiskNumber = 1,
                Model = "Crucial SATA SSD",
                BusType = StorageBusType.Sata,
                PartitionStyle = PartitionTableStyle.Gpt,
                TotalSizeBytes = 512_000_000_000,
                IsAccessible = true,
                Partitions =
                [
                    new NativeDiskPartitionSnapshot { DiskNumber = 1, PartitionNumber = 1, PartitionLengthBytes = 256_000_000_000, PartitionStyle = PartitionTableStyle.Gpt },
                    new NativeDiskPartitionSnapshot { DiskNumber = 1, PartitionNumber = 2, PartitionLengthBytes = 50_000_000_000, PartitionStyle = PartitionTableStyle.Gpt }
                ]
            },
            new()
            {
                DiskNumber = 2,
                Model = "SanDisk USB 3.2",
                BusType = StorageBusType.Usb,
                PartitionStyle = PartitionTableStyle.Mbr,
                TotalSizeBytes = 32_000_000_000,
                IsRemovable = true,
                IsAccessible = true,
                Partitions =
                [
                    new NativeDiskPartitionSnapshot { DiskNumber = 2, PartitionNumber = 1, PartitionLengthBytes = 32_000_000_000, PartitionStyle = PartitionTableStyle.Mbr }
                ]
            }
        };

        var service = new StorageDiscoveryService(new StubNativeStorageProbe(volumes, disks), new CapturingLogger());
        var reportedPercentages = new List<double>();
        var progress = new Progress<WindowsDetectionProgress>(p => reportedPercentages.Add(p.Percentage));

        var result = await service.DiscoverStorageAsync(progress);

        Assert.False(result.WasCancelled);
        Assert.Equal(3, result.Disks.Count);
        Assert.Equal(5, result.Partitions.Count);

        var unmountedEfi = result.Partitions.Single(p => p.DiskNumber == 0 && p.PartitionNumber == 1);
        Assert.False(unmountedEfi.IsAccessible);
        Assert.False(unmountedEfi.HasDriveLetter);
        Assert.Contains("no accessible filesystem path", unmountedEfi.AccessibilityNote, StringComparison.OrdinalIgnoreCase);

        var unletteredWin = result.Partitions.Single(p => p.DiskNumber == 1 && p.PartitionNumber == 1);
        Assert.False(unletteredWin.HasDriveLetter);
        Assert.True(unletteredWin.IsAccessible);
        Assert.StartsWith(@"\\?\Volume{", unletteredWin.RootPath);

        var disconnectedVol = result.Partitions.Single(p => p.DiskNumber == 1 && p.PartitionNumber == 2);
        Assert.False(disconnectedVol.IsAccessible);
        Assert.Equal("Device is not ready", disconnectedVol.AccessibilityNote);

        var usbPart = result.Partitions.Single(p => p.DiskNumber == 2);
        Assert.True(usbPart.IsRemovable);
        Assert.Equal("E:", usbPart.DriveLetter);
    }

    [Fact]
    public async Task DiscoverStorageAsync_SupportsCancellationCleanly()
    {
        var service = new StorageDiscoveryService(
            new StubNativeStorageProbe([], []),
            new CapturingLogger());

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await service.DiscoverStorageAsync(cancellationToken: cts.Token);
        Assert.True(result.WasCancelled);
    }
}
