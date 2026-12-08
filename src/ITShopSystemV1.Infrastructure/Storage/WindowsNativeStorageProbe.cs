using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using Microsoft.Win32.SafeHandles;

namespace ITShopSystemV1.Infrastructure.Storage;

/// <summary>
/// Read-only Win32 native storage probe using kernel32 volume APIs and DeviceIoControl queries.
/// </summary>
public sealed class WindowsNativeStorageProbe : INativeStorageProbe
{
    private const uint StoragePropertyDevice = 0;
    private const uint StoragePropertyAccessAlignment = 6;
    private const uint StoragePropertySeekPenalty = 7;
    private const uint StoragePropertyTrim = 8;
    private const uint StoragePropertyDeviceTemperature = 22;

    private static readonly Guid GptEfiSystem = new("C12A7328-F81F-11D2-BA4B-00A0C93EC93B");
    private static readonly Guid GptMicrosoftReserved = new("E3C9E316-0B5C-4DB8-817D-F92DF00215AE");
    private static readonly Guid GptBasicData = new("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7");
    private static readonly Guid GptWindowsRecovery = new("DE94BBA4-06D1-4D40-A16A-BFD50179D6AC");
    private static readonly Guid GptLdmMetadata = new("5808C8AA-7E8F-42E0-85D2-E1E90434CFB3");
    private static readonly Guid GptLdmData = new("AF9B60A0-1431-4F62-BC68-3311714A69AD");
    private static readonly Guid GptStorageSpaces = new("E75CAF8F-F680-4CEE-AFA3-B001E56EFC2D");
    private static readonly Guid GptLinuxFilesystem = new("0FC63DAF-8483-4772-8E79-3D69D8477DE4");
    private static readonly Guid GptLinuxSwap = new("0657FD6D-A4AB-43C4-84E5-0933C84B4F4F");
    private static readonly Guid GptAppleHfs = new("48465300-0000-11AA-AA11-00306543ECAC");
    private static readonly Guid GptAppleApfs = new("7C3457EF-0000-11AA-AA11-00306543ECAC");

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
            out var volumeSerial,
            out _,
            out _,
            fileSystemBuilder,
            (uint)fileSystemBuilder.Capacity);

        var volumeInfoError = hasVolumeInfo ? 0 : Marshal.GetLastWin32Error();
        var formattedSerial = hasVolumeInfo && volumeSerial != 0
            ? $"{volumeSerial >> 16:X4}-{volumeSerial & 0xFFFF:X4}"
            : string.Empty;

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

        var extent = QueryVolumeExtentsAndPartition(volumeGuidPath);
        if (totalBytes <= 0 && extent.PartitionLength > 0)
        {
            totalBytes = extent.PartitionLength;
        }

        var isBitLockerLocked = !hasVolumeInfo && volumeInfoError == NativeStorageMethods.ErrorFveLockedVolume;
        var isAccessible = hasVolumeInfo || hasFreeSpace;
        var accessibilityNote = string.Empty;
        if (!isAccessible)
        {
            accessibilityNote = volumeInfoError switch
            {
                NativeStorageMethods.ErrorFveLockedVolume => "Volume is locked by BitLocker Drive Encryption",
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

        BitLockerVolumeInfo? preDetectedBitLocker = isBitLockerLocked
            ? new BitLockerVolumeInfo
            {
                Status = BitLockerStatus.Locked,
                LockStatusText = "Locked",
                DetectionSource = "Win32 Volume API",
                Details = "Volume returned FVE_E_LOCKED_VOLUME (locked by BitLocker)."
            }
            : null;

        return new NativeVolumeSnapshot
        {
            VolumeGuidPath = volumeGuidPath,
            MountPaths = mountPaths,
            VolumeLabel = hasVolumeInfo ? volumeLabelBuilder.ToString() : string.Empty,
            FileSystem = hasVolumeInfo ? fileSystemBuilder.ToString() : string.Empty,
            VolumeSerialNumber = formattedSerial,
            TotalSizeBytes = totalBytes,
            FreeSpaceBytes = freeBytes,
            StartingOffsetBytes = extent.StartingOffset,
            DiskNumber = extent.DiskNumber,
            PartitionNumber = extent.PartitionNumber,
            PartitionStyle = extent.PartitionStyle,
            PartitionTypeName = extent.PartitionTypeName,
            GptPartitionName = extent.GptPartitionName,
            IsActiveBootPartition = extent.IsActiveBootPartition,
            IsSystemOrReserved = extent.IsSystemOrReserved,
            IsRemovable = isRemovable,
            IsAccessible = isAccessible,
            AccessibilityNote = accessibilityNote,
            BitLocker = preDetectedBitLocker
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

    private static VolumeExtentMetadata QueryVolumeExtentsAndPartition(string volumeGuidPath)
    {
        var devicePath = volumeGuidPath.TrimEnd('\\');
        using var handle = OpenReadOnlyMetadataHandle(devicePath);
        if (handle.IsInvalid)
        {
            return VolumeExtentMetadata.Empty;
        }

        int? diskNumber = null;
        long? extentStartingOffset = null;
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
                if (extentBytes >= 24)
                {
                    extentStartingOffset = BitConverter.ToInt64(extentBuffer, 16);
                }
            }
        }

        int? partitionNumber = null;
        var partitionStyle = PartitionTableStyle.Unknown;
        long partitionLength = 0;
        long? startingOffset = extentStartingOffset;
        var partitionTypeName = string.Empty;
        var gptName = string.Empty;
        var isActiveBoot = false;
        var isSystemOrReserved = false;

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
            startingOffset = BitConverter.ToInt64(partBuffer, 8);
            partitionLength = BitConverter.ToInt64(partBuffer, 16);
            var number = BitConverter.ToUInt32(partBuffer, 24);
            if (number > 0)
            {
                partitionNumber = unchecked((int)number);
            }

            (partitionTypeName, gptName, isActiveBoot, isSystemOrReserved) =
                ParsePartitionTypeMetadata(partBuffer, 0, (int)partBytes, partitionStyle);
        }

        return new VolumeExtentMetadata(
            diskNumber,
            partitionNumber,
            partitionStyle,
            partitionLength,
            startingOffset,
            partitionTypeName,
            gptName,
            isActiveBoot,
            isSystemOrReserved);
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

        var (model, serial, firmware, busType, isRemovable) = QueryStorageDescriptor(handle);
        var mediaType = QueryMediaType(handle, busType, isRemovable);
        var (logicalSector, physicalSector) = QuerySectorSizes(handle);
        var temperature = QueryTemperatureCelsius(handle);
        var smartPredictFailure = TryQuerySmartPredictFailure(devicePath);
        var totalSizeBytes = QueryDiskLength(handle);
        var (style, partitions, layoutStatus) = QueryDriveLayout(handle, diskNumber);

        return new NativeDiskSnapshot
        {
            DiskNumber = diskNumber,
            Model = string.IsNullOrWhiteSpace(model) ? $"PhysicalDrive{diskNumber}" : model,
            SerialNumber = serial,
            FirmwareRevision = firmware,
            BusType = busType,
            MediaType = mediaType,
            PartitionStyle = style,
            TotalSizeBytes = totalSizeBytes,
            LogicalSectorSizeBytes = logicalSector,
            PhysicalSectorSizeBytes = physicalSector,
            SmartPredictFailure = smartPredictFailure,
            TemperatureCelsius = temperature,
            IsRemovable = isRemovable,
            IsAccessible = true,
            StatusMessage = layoutStatus,
            Partitions = partitions
        };
    }

    private static (string Model, string Serial, string Firmware, StorageBusType BusType, bool IsRemovable)
        QueryStorageDescriptor(SafeFileHandle handle)
    {
        var query = BuildStoragePropertyQuery(StoragePropertyDevice);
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
            return (string.Empty, string.Empty, string.Empty, StorageBusType.Unknown, false);
        }

        var isRemovable = output[10] != 0;
        var vendorOffset = BitConverter.ToUInt32(output, 12);
        var productOffset = BitConverter.ToUInt32(output, 16);
        var revisionOffset = BitConverter.ToUInt32(output, 20);
        var serialOffset = BitConverter.ToUInt32(output, 24);
        var busRaw = BitConverter.ToUInt32(output, 28);

        var vendor = ReadPrintableAscii(output, vendorOffset, (int)returned);
        var product = ReadPrintableAscii(output, productOffset, (int)returned);
        var revision = ReadPrintableAscii(output, revisionOffset, (int)returned);
        var serial = ReadPrintableAscii(output, serialOffset, (int)returned);

        var combinedModel = CombineVendorAndProduct(vendor, product);
        return (combinedModel, serial, revision, MapBusType(busRaw), isRemovable);
    }

    private static StorageMediaType QueryMediaType(SafeFileHandle handle, StorageBusType busType, bool isRemovable)
    {
        if (busType == StorageBusType.Nvme)
        {
            return StorageMediaType.NvmeSsd;
        }

        if (busType == StorageBusType.Virtual)
        {
            return StorageMediaType.Virtual;
        }

        if (isRemovable)
        {
            return StorageMediaType.Removable;
        }

        // StorageDeviceSeekPenaltyProperty (PropertyId = 7) -> DEVICE_SEEK_PENALTY_DESCRIPTOR
        var seekQuery = BuildStoragePropertyQuery(StoragePropertySeekPenalty);
        var seekOutput = new byte[16];
        if (NativeStorageMethods.DeviceIoControl(
                handle,
                NativeStorageMethods.IoctlStorageQueryProperty,
                seekQuery,
                (uint)seekQuery.Length,
                seekOutput,
                (uint)seekOutput.Length,
                out var seekReturned,
                IntPtr.Zero) && seekReturned >= 9)
        {
            return seekOutput[8] == 0 ? StorageMediaType.Ssd : StorageMediaType.Hdd;
        }

        // Secondary hint: StorageDeviceTrimProperty (PropertyId = 8) -> DEVICE_TRIM_DESCRIPTOR
        var trimQuery = BuildStoragePropertyQuery(StoragePropertyTrim);
        var trimOutput = new byte[16];
        if (NativeStorageMethods.DeviceIoControl(
                handle,
                NativeStorageMethods.IoctlStorageQueryProperty,
                trimQuery,
                (uint)trimQuery.Length,
                trimOutput,
                (uint)trimOutput.Length,
                out var trimReturned,
                IntPtr.Zero) && trimReturned >= 9 && trimOutput[8] != 0)
        {
            return StorageMediaType.Ssd;
        }

        return StorageMediaType.Unknown;
    }

    private static (int? LogicalBytes, int? PhysicalBytes) QuerySectorSizes(SafeFileHandle handle)
    {
        var query = BuildStoragePropertyQuery(StoragePropertyAccessAlignment);
        var output = new byte[32];
        if (!NativeStorageMethods.DeviceIoControl(
                handle,
                NativeStorageMethods.IoctlStorageQueryProperty,
                query,
                (uint)query.Length,
                output,
                (uint)output.Length,
                out var returned,
                IntPtr.Zero) || returned < 24)
        {
            return (null, null);
        }

        var logical = BitConverter.ToUInt32(output, 16);
        var physical = BitConverter.ToUInt32(output, 20);
        int? logicalResult = logical is >= 512 and <= 65536 ? (int)logical : null;
        int? physicalResult = physical is >= 512 and <= 65536 ? (int)physical : null;
        return (logicalResult, physicalResult);
    }

    private static int? QueryTemperatureCelsius(SafeFileHandle handle)
    {
        var query = BuildStoragePropertyQuery(StoragePropertyDeviceTemperature);
        var output = new byte[128];
        if (!NativeStorageMethods.DeviceIoControl(
                handle,
                NativeStorageMethods.IoctlStorageQueryProperty,
                query,
                (uint)query.Length,
                output,
                (uint)output.Length,
                out var returned,
                IntPtr.Zero) || returned < 28)
        {
            return null;
        }

        var infoCount = BitConverter.ToUInt16(output, 12);
        if (infoCount < 1)
        {
            return null;
        }

        var celsius = BitConverter.ToInt16(output, 26);
        return celsius is >= 1 and <= 115 ? celsius : null;
    }

    private static bool? TryQuerySmartPredictFailure(string devicePath)
    {
        try
        {
            using var readHandle = NativeStorageMethods.CreateFileW(
                devicePath,
                NativeStorageMethods.GenericRead,
                NativeStorageMethods.FileShareRead | NativeStorageMethods.FileShareWrite | NativeStorageMethods.FileShareDelete,
                IntPtr.Zero,
                NativeStorageMethods.OpenExisting,
                0,
                IntPtr.Zero);

            if (readHandle.IsInvalid)
            {
                return null;
            }

            var output = new byte[516];
            if (NativeStorageMethods.DeviceIoControl(
                    readHandle,
                    NativeStorageMethods.IoctlStoragePredictFailure,
                    null,
                    0,
                    output,
                    (uint)output.Length,
                    out var returned,
                    IntPtr.Zero) && returned >= 4)
            {
                return BitConverter.ToUInt32(output, 0) != 0;
            }
        }
        catch
        {
            // SMART predict failure is optional and unsupported on many USB bridges / virtual disks.
        }

        return null;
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

            var (typeName, gptName, isActiveBoot, isSystemOrReserved) =
                ParsePartitionTypeMetadata(buffer, offset, (int)returned, entryStyle);

            list.Add(new NativeDiskPartitionSnapshot
            {
                DiskNumber = diskNumber,
                PartitionNumber = unchecked((int)partitionNumber),
                StartingOffset = startingOffset,
                PartitionLengthBytes = partitionLength,
                PartitionStyle = entryStyle,
                PartitionTypeName = typeName,
                GptPartitionName = gptName,
                IsActiveBootPartition = isActiveBoot,
                IsSystemOrReserved = isSystemOrReserved
            });
        }

        return (style, list, string.Empty);
    }

    private static (string TypeName, string GptName, bool IsActiveBoot, bool IsSystemOrReserved)
        ParsePartitionTypeMetadata(byte[] buffer, int entryOffset, int validLength, PartitionTableStyle style)
    {
        if (style == PartitionTableStyle.Gpt && entryOffset + 48 <= validLength)
        {
            var typeGuid = new Guid(buffer.AsSpan(entryOffset + 32, 16));
            var (name, isSystem) = MapGptPartitionType(typeGuid);

            var gptLabel = string.Empty;
            if (entryOffset + 144 <= validLength)
            {
                var rawName = Encoding.Unicode.GetString(buffer, entryOffset + 72, 72);
                var nullIdx = rawName.IndexOf('\0');
                gptLabel = (nullIdx >= 0 ? rawName[..nullIdx] : rawName).Trim();
            }

            return (name, gptLabel, typeGuid == GptEfiSystem, isSystem);
        }

        if (style == PartitionTableStyle.Mbr && entryOffset + 35 <= validLength)
        {
            var mbrType = buffer[entryOffset + 32];
            var bootIndicator = buffer[entryOffset + 33] != 0;
            var (name, isSystem) = MapMbrPartitionType(mbrType);
            return (name, string.Empty, bootIndicator, isSystem);
        }

        return (string.Empty, string.Empty, false, false);
    }

    private static (string Name, bool IsSystemOrReserved) MapGptPartitionType(Guid typeGuid)
    {
        if (typeGuid == GptEfiSystem) return ("EFI System (ESP)", true);
        if (typeGuid == GptMicrosoftReserved) return ("Microsoft Reserved (MSR)", true);
        if (typeGuid == GptBasicData) return ("Basic Data", false);
        if (typeGuid == GptWindowsRecovery) return ("Windows Recovery (WinRE)", true);
        if (typeGuid == GptLdmMetadata) return ("Dynamic Disk Metadata (LDM)", true);
        if (typeGuid == GptLdmData) return ("Dynamic Disk Data (LDM)", false);
        if (typeGuid == GptStorageSpaces) return ("Storage Spaces", false);
        if (typeGuid == GptLinuxFilesystem) return ("Linux Filesystem", false);
        if (typeGuid == GptLinuxSwap) return ("Linux Swap", true);
        if (typeGuid == GptAppleHfs) return ("Apple HFS+", false);
        if (typeGuid == GptAppleApfs) return ("Apple APFS", false);
        return (typeGuid == Guid.Empty ? string.Empty : "GPT Partition", false);
    }

    private static (string Name, bool IsSystemOrReserved) MapMbrPartitionType(byte mbrType) => mbrType switch
    {
        0x07 => ("NTFS / exFAT", false),
        0x0B or 0x0C => ("FAT32", false),
        0x06 or 0x0E => ("FAT16", false),
        0x01 => ("FAT12", false),
        0x05 or 0x0F => ("Extended Partition", true),
        0x17 => ("Hidden NTFS", false),
        0x27 => ("Windows Recovery (WinRE)", true),
        0x42 => ("Dynamic Disk (LDM)", false),
        0x82 => ("Linux Swap", true),
        0x83 => ("Linux Filesystem", false),
        0xEE => ("GPT Protective", true),
        0xEF => ("EFI System", true),
        0x00 => (string.Empty, false),
        _ => ($"MBR (0x{mbrType:X2})", false)
    };

    private static byte[] BuildStoragePropertyQuery(uint propertyId)
    {
        var query = new byte[12];
        BitConverter.GetBytes(propertyId).CopyTo(query, 0);
        // QueryType at offset 4 remains 0 (PropertyStandardQuery).
        return query;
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

    private static string CombineVendorAndProduct(string vendor, string product)
    {
        if (string.IsNullOrWhiteSpace(vendor))
        {
            return product;
        }

        if (string.IsNullOrWhiteSpace(product))
        {
            return vendor;
        }

        return product.StartsWith(vendor, StringComparison.OrdinalIgnoreCase)
            ? product
            : $"{vendor} {product}".Trim();
    }

    private static string ReadPrintableAscii(byte[] buffer, uint offset, int validLength)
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

        var raw = Encoding.ASCII.GetString(buffer, start, end - start);
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (ch is >= ' ' and <= '~')
            {
                sb.Append(ch);
            }
        }

        return sb.ToString().Trim();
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

    private readonly record struct VolumeExtentMetadata(
        int? DiskNumber,
        int? PartitionNumber,
        PartitionTableStyle PartitionStyle,
        long PartitionLength,
        long? StartingOffset,
        string PartitionTypeName,
        string GptPartitionName,
        bool IsActiveBootPartition,
        bool IsSystemOrReserved)
    {
        public static VolumeExtentMetadata Empty => new(
            null,
            null,
            PartitionTableStyle.Unknown,
            0,
            null,
            string.Empty,
            string.Empty,
            false,
            false);
    }
}
