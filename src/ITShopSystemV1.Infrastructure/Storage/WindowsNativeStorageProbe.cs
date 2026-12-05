using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using Microsoft.Win32.SafeHandles;

namespace ITShopSystemV1.Infrastructure.Storage;

/// <summary>
/// Read-only Win32 native storage probe using kernel32 volume APIs and DeviceIoControl queries.
/// </summary>
public sealed class WindowsNativeStorageProbe : INativeStorageProbe
{
    private readonly IAppLogger _logger;

    public WindowsNativeStorageProbe(IAppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<NativeVolumeSnapshot> EnumerateVolumes(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            return Array.Empty<NativeVolumeSnapshot>();
        }

        var results = new List<NativeVolumeSnapshot>();
        var buffer = new StringBuilder(1024);

        using var handle = NativeStorageMethods.FindFirstVolumeW(buffer, (uint)buffer.Capacity);
        if (handle.IsInvalid)
        {
            var err = Marshal.GetLastWin32Error();
            _logger.Warning("FindFirstVolumeW failed with Win32 error {Win32Error}.", err);
            return results;
        }

        do
        {
            cancellationToken.ThrowIfCancellationRequested();

            var volumeGuidPath = EnsureTrailingBackslash(buffer.ToString());
            if (!string.IsNullOrWhiteSpace(volumeGuidPath))
            {
                try
                {
                    results.Add(InspectVolume(volumeGuidPath));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.Warning("Failed inspecting volume {VolumeGuidPath}: {Message}", volumeGuidPath, ex.Message);
                    results.Add(new NativeVolumeSnapshot
                    {
                        VolumeGuidPath = volumeGuidPath,
                        IsAccessible = false,
                        AccessibilityNote = ex.Message
                    });
                }
            }

            buffer.Clear();
        }
        while (NativeStorageMethods.FindNextVolumeW(handle, buffer, (uint)buffer.Capacity));

        return results;
    }

    public IReadOnlyList<NativeDiskSnapshot> EnumeratePhysicalDisks(
        IEnumerable<int> candidateDiskNumbers,
        CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            return Array.Empty<NativeDiskSnapshot>();
        }

        var diskNumbers = new SortedSet<int>(candidateDiskNumbers);
        for (var i = 0; i < 16; i++)
        {
            diskNumbers.Add(i);
        }

        var disks = new List<NativeDiskSnapshot>();
        foreach (var diskNumber in diskNumbers)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var snapshot = TryInspectPhysicalDisk(diskNumber);
            if (snapshot is not null)
            {
                disks.Add(snapshot);
            }
        }

        return disks;
    }

    private static NativeVolumeSnapshot InspectVolume(string volumeGuidPath)
    {
        var mountPaths = GetMountPaths(volumeGuidPath);
        var driveType = NativeStorageMethods.GetDriveTypeW(volumeGuidPath);
        var isRemovable = driveType is NativeStorageMethods.DriveRemovable or NativeStorageMethods.DriveCdRom;

        var volumeLabelBuilder = new StringBuilder(261);
        var fileSystemBuilder = new StringBuilder(64);

        var hasVolumeInfo = NativeStorageMethods.GetVolumeInformationW(
            volumeGuidPath,
            volumeLabelBuilder,
            (uint)volumeLabelBuilder.Capacity,
            out _,
            out _,
            out _,
            fileSystemBuilder,
            (uint)fileSystemBuilder.Capacity);

        var volumeInfoError = hasVolumeInfo ? 0 : Marshal.GetLastWin32Error();

        long totalBytes = 0;
        long? freeBytes = null;
        var hasFreeSpace = NativeStorageMethods.GetDiskFreeSpaceExW(
            volumeGuidPath,
            out _,
            out var totalNumberOfBytes,
            out var totalNumberOfFreeBytes);

        if (hasFreeSpace)
        {
            totalBytes = ClampToInt64(totalNumberOfBytes);
            freeBytes = ClampToInt64(totalNumberOfFreeBytes);
        }

        var (diskNumber, partitionNumber, partitionStyle, partitionLength) = QueryVolumeExtentsAndPartition(volumeGuidPath);
        if (totalBytes <= 0 && partitionLength > 0)
        {
            totalBytes = partitionLength;
        }

        var isAccessible = hasVolumeInfo || hasFreeSpace;
        var accessibilityNote = string.Empty;
        if (!isAccessible)
        {
            accessibilityNote = volumeInfoError switch
            {
                NativeStorageMethods.ErrorAccessDenied => "Access denied to volume",
                NativeStorageMethods.ErrorNotReady => "Device is not ready",
                0 => "Volume is not readable",
                _ => new Win32Exception(volumeInfoError).Message
            };
        }
        else if (mountPaths.Count == 0)
        {
            accessibilityNote = "No drive letter assigned (accessible via Volume GUID)";
        }

        return new NativeVolumeSnapshot
        {
            VolumeGuidPath = volumeGuidPath,
            MountPaths = mountPaths,
            VolumeLabel = hasVolumeInfo ? volumeLabelBuilder.ToString() : string.Empty,
            FileSystem = hasVolumeInfo ? fileSystemBuilder.ToString() : string.Empty,
            TotalSizeBytes = totalBytes,
            FreeSpaceBytes = freeBytes,
            DiskNumber = diskNumber,
            PartitionNumber = partitionNumber,
            PartitionStyle = partitionStyle,
            IsRemovable = isRemovable,
            IsAccessible = isAccessible,
            AccessibilityNote = accessibilityNote
        };
    }

    private static IReadOnlyList<string> GetMountPaths(string volumeGuidPath)
    {
        uint requiredLength = 0;
        var buffer = new char[512];
        if (!NativeStorageMethods.GetVolumePathNamesForVolumeNameW(
                volumeGuidPath,
                buffer,
                (uint)buffer.Length,
                out requiredLength))
        {
            var err = Marshal.GetLastWin32Error();
            if (err == NativeStorageMethods.ErrorMoreData && requiredLength > buffer.Length && requiredLength <= 32768)
            {
                buffer = new char[requiredLength];
                if (!NativeStorageMethods.GetVolumePathNamesForVolumeNameW(
                        volumeGuidPath,
                        buffer,
                        (uint)buffer.Length,
                        out _))
                {
                    return Array.Empty<string>();
                }
            }
            else
            {
                return Array.Empty<string>();
            }
        }

        var raw = new string(buffer);
        return raw.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static (int? DiskNumber, int? PartitionNumber, PartitionTableStyle PartitionStyle, long PartitionLength)
        QueryVolumeExtentsAndPartition(string volumeGuidPath)
    {
        var devicePath = volumeGuidPath.TrimEnd('\\');
        using var handle = OpenReadOnlyMetadataHandle(devicePath);
        if (handle.IsInvalid)
        {
            return (null, null, PartitionTableStyle.Unknown, 0);
        }

        int? diskNumber = null;
        var extentBuffer = new byte[1024];
        if (NativeStorageMethods.DeviceIoControl(
                handle,
                NativeStorageMethods.IoctlVolumeGetVolumeDiskExtents,
                null,
                0,
                extentBuffer,
                (uint)extentBuffer.Length,
                out var extentBytes,
                IntPtr.Zero) && extentBytes >= 12)
        {
            var extentCount = BitConverter.ToUInt32(extentBuffer, 0);
            if (extentCount >= 1)
            {
                diskNumber = unchecked((int)BitConverter.ToUInt32(extentBuffer, 8));
            }
        }

        int? partitionNumber = null;
        var partitionStyle = PartitionTableStyle.Unknown;
        long partitionLength = 0;

        var partBuffer = new byte[256];
        if (NativeStorageMethods.DeviceIoControl(
                handle,
                NativeStorageMethods.IoctlDiskGetPartitionInfoEx,
                null,
                0,
                partBuffer,
                (uint)partBuffer.Length,
                out var partBytes,
                IntPtr.Zero) && partBytes >= 28)
        {
            partitionStyle = MapPartitionStyle(BitConverter.ToInt32(partBuffer, 0));
            partitionLength = BitConverter.ToInt64(partBuffer, 16);
            var number = BitConverter.ToUInt32(partBuffer, 24);
            if (number > 0)
            {
                partitionNumber = unchecked((int)number);
            }
        }

        return (diskNumber, partitionNumber, partitionStyle, partitionLength);
    }

    private NativeDiskSnapshot? TryInspectPhysicalDisk(int diskNumber)
    {
        var devicePath = $@"\\.\PhysicalDrive{diskNumber}";
        using var handle = OpenReadOnlyMetadataHandle(devicePath);
        if (handle.IsInvalid)
        {
            var err = Marshal.GetLastWin32Error();
            if (err == NativeStorageMethods.ErrorAccessDenied)
            {
                return new NativeDiskSnapshot
                {
                    DiskNumber = diskNumber,
                    Model = $"PhysicalDrive{diskNumber}",
                    IsAccessible = false,
                    StatusMessage = "Access denied reading disk descriptor (elevated permissions may be required)."
                };
            }

            return null;
        }

        var (model, serial, busType, isRemovable) = QueryStorageDescriptor(handle);
        var totalSizeBytes = QueryDiskLength(handle);
        var (style, partitions, layoutStatus) = QueryDriveLayout(handle, diskNumber);

        return new NativeDiskSnapshot
        {
            DiskNumber = diskNumber,
            Model = string.IsNullOrWhiteSpace(model) ? $"PhysicalDrive{diskNumber}" : model,
            SerialNumber = serial,
            BusType = busType,
            PartitionStyle = style,
            TotalSizeBytes = totalSizeBytes,
            IsRemovable = isRemovable,
            IsAccessible = true,
            StatusMessage = layoutStatus,
            Partitions = partitions
        };
    }

    private static (string Model, string Serial, StorageBusType BusType, bool IsRemovable) QueryStorageDescriptor(SafeFileHandle handle)
    {
        var query = new byte[12];
        var output = new byte[2048];
        if (!NativeStorageMethods.DeviceIoControl(
                handle,
                NativeStorageMethods.IoctlStorageQueryProperty,
                query,
                (uint)query.Length,
                output,
                (uint)output.Length,
                out var returned,
                IntPtr.Zero) || returned < 32)
        {
            return (string.Empty, string.Empty, StorageBusType.Unknown, false);
        }

        var isRemovable = output[10] != 0;
        var vendorOffset = BitConverter.ToUInt32(output, 12);
        var productOffset = BitConverter.ToUInt32(output, 16);
        var serialOffset = BitConverter.ToUInt32(output, 24);
        var busRaw = BitConverter.ToUInt32(output, 28);

        var vendor = ReadNullTerminatedAscii(output, vendorOffset, (int)returned);
        var product = ReadNullTerminatedAscii(output, productOffset, (int)returned);
        var serial = ReadNullTerminatedAscii(output, serialOffset, (int)returned);

        var combinedModel = string.Join(" ", new[] { vendor, product }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
        return (combinedModel, serial, MapBusType(busRaw), isRemovable);
    }

    private static long QueryDiskLength(SafeFileHandle handle)
    {
        var buffer = new byte[16];
        if (NativeStorageMethods.DeviceIoControl(
                handle,
                NativeStorageMethods.IoctlDiskGetLengthInfo,
                null,
                0,
                buffer,
                (uint)buffer.Length,
                out var returned,
                IntPtr.Zero) && returned >= 8)
        {
            return BitConverter.ToInt64(buffer, 0);
        }

        return 0;
    }

    private static (PartitionTableStyle Style, IReadOnlyList<NativeDiskPartitionSnapshot> Partitions, string Status)
        QueryDriveLayout(SafeFileHandle handle, int diskNumber)
    {
        var buffer = new byte[48 + (128 * 144)];
        if (!NativeStorageMethods.DeviceIoControl(
                handle,
                NativeStorageMethods.IoctlDiskGetDriveLayoutEx,
                null,
                0,
                buffer,
                (uint)buffer.Length,
                out var returned,
                IntPtr.Zero))
        {
            var err = Marshal.GetLastWin32Error();
            return (PartitionTableStyle.Unknown, Array.Empty<NativeDiskPartitionSnapshot>(),
                err == NativeStorageMethods.ErrorAccessDenied
                    ? "Partition layout requires elevated access."
                    : string.Empty);
        }

        if (returned < 48)
        {
            return (PartitionTableStyle.Unknown, Array.Empty<NativeDiskPartitionSnapshot>(), string.Empty);
        }

        var style = MapPartitionStyle(BitConverter.ToInt32(buffer, 0));
        var count = Math.Clamp(BitConverter.ToInt32(buffer, 4), 0, 128);
        var list = new List<NativeDiskPartitionSnapshot>();

        for (var i = 0; i < count; i++)
        {
            var offset = 48 + (i * 144);
            if (offset + 32 > returned)
            {
                break;
            }

            var entryStyle = MapPartitionStyle(BitConverter.ToInt32(buffer, offset));
            var startingOffset = BitConverter.ToInt64(buffer, offset + 8);
            var partitionLength = BitConverter.ToInt64(buffer, offset + 16);
            var partitionNumber = BitConverter.ToUInt32(buffer, offset + 24);

            if (partitionLength <= 0 || partitionNumber == 0)
            {
                continue;
            }

            list.Add(new NativeDiskPartitionSnapshot
            {
                DiskNumber = diskNumber,
                PartitionNumber = unchecked((int)partitionNumber),
                StartingOffset = startingOffset,
                PartitionLengthBytes = partitionLength,
                PartitionStyle = entryStyle
            });
        }

        return (style, list, string.Empty);
    }

    private static SafeFileHandle OpenReadOnlyMetadataHandle(string devicePath)
    {
        return NativeStorageMethods.CreateFileW(
            devicePath,
            dwDesiredAccess: 0,
            NativeStorageMethods.FileShareRead | NativeStorageMethods.FileShareWrite | NativeStorageMethods.FileShareDelete,
            IntPtr.Zero,
            NativeStorageMethods.OpenExisting,
            0,
            IntPtr.Zero);
    }

    private static string ReadNullTerminatedAscii(byte[] buffer, uint offset, int validLength)
    {
        if (offset == 0 || offset >= validLength)
        {
            return string.Empty;
        }

        var start = (int)offset;
        var end = start;
        while (end < validLength && buffer[end] != 0)
        {
            end++;
        }

        return Encoding.ASCII.GetString(buffer, start, end - start).Trim();
    }

    private static PartitionTableStyle MapPartitionStyle(int value) => value switch
    {
        0 => PartitionTableStyle.Mbr,
        1 => PartitionTableStyle.Gpt,
        2 => PartitionTableStyle.Raw,
        _ => PartitionTableStyle.Unknown
    };

    private static StorageBusType MapBusType(uint value) => value switch
    {
        1 => StorageBusType.Scsi,
        3 => StorageBusType.Ata,
        7 => StorageBusType.Usb,
        8 => StorageBusType.Raid,
        11 => StorageBusType.Sata,
        14 or 15 => StorageBusType.Virtual,
        17 => StorageBusType.Nvme,
        _ => StorageBusType.Unknown
    };

    private static long ClampToInt64(ulong value) =>
        value > long.MaxValue ? long.MaxValue : (long)value;

    private static string EnsureTrailingBackslash(string path) =>
        string.IsNullOrWhiteSpace(path)
            ? string.Empty
            : (path.EndsWith('\\') ? path : path + "\\");
}
