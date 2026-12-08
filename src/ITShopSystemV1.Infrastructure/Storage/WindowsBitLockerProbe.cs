using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using Microsoft.Win32.SafeHandles;

namespace ITShopSystemV1.Infrastructure.Storage;

/// <summary>
/// Multi-layer, zero-WMI, strictly read-only BitLocker detector supporting Standard Windows
/// (both elevated and non-elevated) as well as WinPE images:
/// 1. manage-bde.exe -status (richest metadata when available and elevated / in WinPE)
/// 2. Windows Shell System.Volume.BitLockerProtection (works without Administrator on Windows)
/// 3. Raw boot sector '-FVE-FS-' signature scan (works in stripped WinPE and on unlettered/locked volumes)
/// </summary>
public sealed class WindowsBitLockerProbe : IBitLockerProbe
{
    private const int ManageBdeTimeoutMs = 6000;
    private const int ShellPropertyTimeoutMs = 4000;
    private const ushort VtI4 = 3;
    private const ushort VtUi4 = 19;

    private readonly IAppLogger _logger;

    public WindowsBitLockerProbe(IAppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyDictionary<string, BitLockerVolumeInfo> ProbePartitions(
        IReadOnlyList<StoragePartition> partitions,
        IReadOnlyList<NativeDiskSnapshot> disks,
        CancellationToken cancellationToken)
    {
        var results = new Dictionary<string, BitLockerVolumeInfo>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows() || partitions.Count == 0)
        {
            return results;
        }

        // Layer 1: manage-bde.exe -status (single fast invocation across all volumes)
        var bdeByLetter = new Dictionary<string, BitLockerVolumeInfo>(StringComparer.OrdinalIgnoreCase);
        var bdeByGuid = new Dictionary<string, BitLockerVolumeInfo>(StringComparer.OrdinalIgnoreCase);
        TryQueryManageBde(bdeByLetter, bdeByGuid, cancellationToken);

        foreach (var part in partitions)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!string.IsNullOrWhiteSpace(part.DriveLetter) &&
                bdeByLetter.TryGetValue(part.DriveLetter, out var letterInfo))
            {
                results[part.Id] = letterInfo;
                continue;
            }

            if (!string.IsNullOrWhiteSpace(part.VolumeGuidPath) &&
                bdeByGuid.TryGetValue(NormalizeTrailingBackslash(part.VolumeGuidPath), out var guidInfo))
            {
                results[part.Id] = guidInfo;
            }
        }

        // Layer 2: Windows Shell property System.Volume.BitLockerProtection (no elevation required)
        var unresolvedWithLetters = partitions
            .Where(p => !results.ContainsKey(p.Id) && p.HasDriveLetter)
            .ToArray();

        if (unresolvedWithLetters.Length > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var shellStates = TryQueryShellBitLockerStates(
                unresolvedWithLetters.Select(p => p.DriveLetter).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());

            foreach (var part in unresolvedWithLetters)
            {
                if (shellStates.TryGetValue(part.DriveLetter, out var shellInfo))
                {
                    results[part.Id] = shellInfo;
                }
            }
        }

        // Layer 3: Raw boot sector '-FVE-FS-' check (WinPE / unlettered / locked volumes)
        var sectorSizeByDisk = disks.ToDictionary(
            d => d.DiskNumber,
            d => d.LogicalSectorSizeBytes is > 0 and <= 65536 ? d.LogicalSectorSizeBytes.Value : 512);

        var remaining = partitions.Where(p => !results.ContainsKey(p.Id)).ToArray();
        var openDiskHandles = new Dictionary<int, SafeFileHandle?>();

        try
        {
            foreach (var part in remaining)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (IsBitLockerNotApplicablePartition(part))
                {
                    results[part.Id] = new BitLockerVolumeInfo
                    {
                        Status = BitLockerStatus.NotApplicable,
                        DetectionSource = "Partition Type",
                        Details = string.IsNullOrWhiteSpace(part.PartitionTypeName)
                            ? "System or reserved partition (not BitLocker-encryptable)."
                            : $"{part.PartitionTypeName} partition (not BitLocker-encryptable)."
                    };
                    continue;
                }

                // Prefer pre-detected locked BitLocker status from volume probe error code.
                if (part.BitLocker is { Status: BitLockerStatus.Locked })
                {
                    results[part.Id] = part.BitLocker;
                    continue;
                }

                var signature = TryInspectRawBootSector(part, sectorSizeByDisk, openDiskHandles);
                if (signature == BootSectorSignatureKind.BitLockerFve)
                {
                    results[part.Id] = new BitLockerVolumeInfo
                    {
                        Status = part.IsAccessible ? BitLockerStatus.Encrypted : BitLockerStatus.Locked,
                        LockStatusText = part.IsAccessible ? "Unlocked" : "Locked",
                        DetectionSource = "Boot Sector (-FVE-FS-)",
                        Details = part.IsAccessible
                            ? "BitLocker -FVE-FS- header found on disk (currently unlocked)."
                            : "BitLocker -FVE-FS- header found on disk (volume is locked)."
                    };
                }
                else if (signature is BootSectorSignatureKind.PlainNtfs or BootSectorSignatureKind.PlainExFat
                         or BootSectorSignatureKind.PlainRefs or BootSectorSignatureKind.PlainFat)
                {
                    // Only treat raw physical disk read as conclusive 'Off' (volume handle reads through fvevol.sys).
                    if (part.DiskNumber.HasValue && part.StartingOffsetBytes.HasValue &&
                        openDiskHandles.TryGetValue(part.DiskNumber.Value, out var dh) &&
                        dh is not null && !dh.IsInvalid)
                    {
                        results[part.Id] = new BitLockerVolumeInfo
                        {
                            Status = BitLockerStatus.Off,
                            DetectionSource = "Boot Sector",
                            Details = "No BitLocker header detected on disk."
                        };
                    }
                    else
                    {
                        results[part.Id] = new BitLockerVolumeInfo
                        {
                            Status = BitLockerStatus.Unknown,
                            DetectionSource = "Unavailable",
                            Details = "Run as Administrator for definitive BitLocker status."
                        };
                    }
                }
                else
                {
                    results[part.Id] = new BitLockerVolumeInfo
                    {
                        Status = BitLockerStatus.Unknown,
                        DetectionSource = "Unavailable",
                        Details = part.IsAccessible
                            ? "BitLocker status requires Administrator rights."
                            : "Partition unreadable; elevate to inspect raw header."
                    };
                }
            }
        }
        finally
        {
            foreach (var handle in openDiskHandles.Values)
            {
                handle?.Dispose();
            }
        }

        return results;
    }

    private void TryQueryManageBde(
        Dictionary<string, BitLockerVolumeInfo> byLetter,
        Dictionary<string, BitLockerVolumeInfo> byGuid,
        CancellationToken cancellationToken)
    {
        var toolPath = ResolveManageBdePath();
        if (string.IsNullOrWhiteSpace(toolPath))
        {
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = toolPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-status");

            using var process = Process.Start(psi);
            if (process is null)
            {
                return;
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linkedCts.CancelAfter(ManageBdeTimeoutMs);

            try
            {
                process.WaitForExitAsync(linkedCts.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                TryKillProcess(process);
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                _logger.Debug("manage-bde.exe -status timed out after {TimeoutMs} ms.", ManageBdeTimeoutMs);
                return;
            }

            var stdout = stdoutTask.Wait(1000, cancellationToken) ? stdoutTask.Result : string.Empty;
            _ = stderrTask.Wait(500, cancellationToken);

            if (string.IsNullOrWhiteSpace(stdout))
            {
                return;
            }

            var parsed = ManageBdeOutputParser.Parse(stdout);
            foreach (var entry in parsed)
            {
                if (!string.IsNullOrWhiteSpace(entry.DriveLetter))
                {
                    byLetter[entry.DriveLetter] = entry.Info;
                }

                if (!string.IsNullOrWhiteSpace(entry.VolumeGuidPath))
                {
                    byGuid[NormalizeTrailingBackslash(entry.VolumeGuidPath)] = entry.Info;
                }
            }

            _logger.Debug("manage-bde.exe -status parsed {Count} volume(s).", parsed.Count);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug("manage-bde.exe BitLocker probe skipped: {Message}", ex.Message);
        }
    }

    private IReadOnlyDictionary<string, BitLockerVolumeInfo> TryQueryShellBitLockerStates(string[] driveLetters)
    {
        var output = new ConcurrentDictionary<string, BitLockerVolumeInfo>(StringComparer.OrdinalIgnoreCase);

        try
        {
            // Shell property handlers expect an STA thread.
            var worker = new Thread(() =>
            {
                try
                {
                    var keyHr = PSGetPropertyKeyFromName("System.Volume.BitLockerProtection", out var propertyKey);
                    if (keyHr != 0)
                    {
                        return;
                    }

                    var storeIid = typeof(IPropertyStore).GUID;

                    foreach (var letter in driveLetters)
                    {
                        var rootPath = letter.EndsWith('\\') ? letter : letter + "\\";
                        IPropertyStore? store = null;
                        var pv = default(PropVariant);
                        try
                        {
                            var hr = SHGetPropertyStoreFromParsingName(
                                rootPath,
                                IntPtr.Zero,
                                0, // GPS_DEFAULT (read-only)
                                ref storeIid,
                                out store);

                            if (hr != 0 || store is null)
                            {
                                continue;
                            }

                            var getHr = store.GetValue(ref propertyKey, out pv);
                            if (getHr != 0)
                            {
                                continue;
                            }

                            if (pv.vt is VtI4 or VtUi4)
                            {
                                var code = unchecked((int)pv.data1.ToInt64());
                                var mapped = MapShellProtectionCode(code);
                                if (mapped is not null)
                                {
                                    output[letter] = mapped;
                                }
                            }
                        }
                        catch
                        {
                            // Skip individual volume failure cleanly.
                        }
                        finally
                        {
                            _ = PropVariantClear(ref pv);
                            if (store is not null)
                            {
                                Marshal.ReleaseComObject(store);
                            }
                        }
                    }
                }
                catch
                {
                    // Stripped WinPE images may lack propsys.dll / shell32.dll handlers.
                }
            })
            {
                IsBackground = true,
                Name = "BitLockerShellPropertyProbe"
            };

            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            if (!worker.Join(ShellPropertyTimeoutMs))
            {
                _logger.Debug("Shell BitLocker property probe timed out after {TimeoutMs} ms.", ShellPropertyTimeoutMs);
            }
        }
        catch (Exception ex)
        {
            _logger.Debug("Shell BitLocker property probe unavailable: {Message}", ex.Message);
        }

        return output;
    }

    internal static BitLockerVolumeInfo? MapShellProtectionCode(int code) => code switch
    {
        1 => new BitLockerVolumeInfo
        {
            Status = BitLockerStatus.Protected,
            ProtectionStatusText = "Protection On",
            LockStatusText = "Unlocked",
            DetectionSource = "Windows Shell",
            Details = "BitLocker protection is enabled."
        },
        2 => new BitLockerVolumeInfo
        {
            Status = BitLockerStatus.Off,
            ProtectionStatusText = "Protection Off",
            LockStatusText = "Unlocked",
            DetectionSource = "Windows Shell",
            Details = "BitLocker is off (not encrypted)."
        },
        3 => new BitLockerVolumeInfo
        {
            Status = BitLockerStatus.Encrypting,
            ProtectionStatusText = "Protection Off",
            LockStatusText = "Unlocked",
            DetectionSource = "Windows Shell",
            Details = "Encryption in progress or paused."
        },
        4 => new BitLockerVolumeInfo
        {
            Status = BitLockerStatus.Decrypting,
            ProtectionStatusText = "Protection Off",
            LockStatusText = "Unlocked",
            DetectionSource = "Windows Shell",
            Details = "Decryption in progress or paused."
        },
        5 => new BitLockerVolumeInfo
        {
            Status = BitLockerStatus.Suspended,
            ProtectionStatusText = "Protection Off",
            LockStatusText = "Unlocked",
            DetectionSource = "Windows Shell",
            Details = "Encrypted, but BitLocker protection is suspended."
        },
        6 => new BitLockerVolumeInfo
        {
            Status = BitLockerStatus.Locked,
            LockStatusText = "Locked",
            DetectionSource = "Windows Shell",
            Details = "Volume is BitLocker-locked."
        },
        7 => new BitLockerVolumeInfo
        {
            Status = BitLockerStatus.NotApplicable,
            DetectionSource = "Windows Shell",
            Details = "Volume is not BitLocker-encryptable."
        },
        8 => new BitLockerVolumeInfo
        {
            Status = BitLockerStatus.WaitingForActivation,
            ProtectionStatusText = "Protection Off",
            LockStatusText = "Unlocked",
            DetectionSource = "Windows Shell",
            Details = "Pre-encrypted (Device Encryption); waiting for activation."
        },
        _ => null
    };

    private static BootSectorSignatureKind TryInspectRawBootSector(
        StoragePartition partition,
        Dictionary<int, int> sectorSizeByDisk,
        Dictionary<int, SafeFileHandle?> openDiskHandles)
    {
        // Preferred: read directly from \\.\PhysicalDriveN at partition StartingOffset (bypasses fvevol.sys).
        if (partition.DiskNumber.HasValue &&
            partition.StartingOffsetBytes.HasValue &&
            partition.StartingOffsetBytes.Value >= 0)
        {
            var diskNum = partition.DiskNumber.Value;
            if (!openDiskHandles.TryGetValue(diskNum, out var diskHandle))
            {
                diskHandle = OpenRawReadHandle($@"\\.\PhysicalDrive{diskNum}");
                openDiskHandles[diskNum] = diskHandle;
            }

            if (diskHandle is not null && !diskHandle.IsInvalid)
            {
                var sectorSize = sectorSizeByDisk.TryGetValue(diskNum, out var s) ? s : 512;
                if (partition.StartingOffsetBytes.Value % sectorSize == 0)
                {
                    var buffer = new byte[Math.Max(512, sectorSize)];
                    if (NativeStorageMethods.SetFilePointerEx(diskHandle, partition.StartingOffsetBytes.Value, out _, 0) &&
                        NativeStorageMethods.ReadFile(diskHandle, buffer, (uint)buffer.Length, out var read, IntPtr.Zero) &&
                        read >= 512)
                    {
                        return BitLockerBootSectorInspector.Inspect(buffer.AsSpan(0, (int)read));
                    }
                }
            }
        }

        // Fallback: read sector 0 of \\?\Volume{...} (detects locked BitLocker volumes in WinPE).
        if (!string.IsNullOrWhiteSpace(partition.VolumeGuidPath))
        {
            using var volHandle = OpenRawReadHandle(partition.VolumeGuidPath.TrimEnd('\\'));
            if (!volHandle.IsInvalid)
            {
                var buffer = new byte[4096];
                if (NativeStorageMethods.ReadFile(volHandle, buffer, (uint)buffer.Length, out var read, IntPtr.Zero) &&
                    read >= 512)
                {
                    return BitLockerBootSectorInspector.Inspect(buffer.AsSpan(0, (int)read));
                }
            }
        }

        return BootSectorSignatureKind.Unknown;
    }

    private static bool IsBitLockerNotApplicablePartition(StoragePartition part)
    {
        if (part.IsSystemOrReserved)
        {
            return true;
        }

        if (part.PartitionTypeName.Contains("EFI System", StringComparison.OrdinalIgnoreCase) ||
            part.PartitionTypeName.Contains("MSR", StringComparison.OrdinalIgnoreCase) ||
            part.PartitionTypeName.Contains("LDM Metadata", StringComparison.OrdinalIgnoreCase) ||
            part.PartitionTypeName.Contains("Linux Swap", StringComparison.OrdinalIgnoreCase) ||
            part.PartitionTypeName.Contains("GPT Protective", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static SafeFileHandle OpenRawReadHandle(string devicePath)
    {
        return NativeStorageMethods.CreateFileW(
            devicePath,
            NativeStorageMethods.GenericRead,
            NativeStorageMethods.FileShareRead | NativeStorageMethods.FileShareWrite | NativeStorageMethods.FileShareDelete,
            IntPtr.Zero,
            NativeStorageMethods.OpenExisting,
            0,
            IntPtr.Zero);
    }

    private static string? ResolveManageBdePath()
    {
        var systemDir = Environment.SystemDirectory;
        if (!Environment.Is64BitProcess && Environment.Is64BitOperatingSystem)
        {
            var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrWhiteSpace(winDir))
            {
                var sysnative = Path.Combine(winDir, "Sysnative", "manage-bde.exe");
                if (File.Exists(sysnative))
                {
                    return sysnative;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(systemDir))
        {
            var candidate = Path.Combine(systemDir, "manage-bde.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }

    private static string NormalizeTrailingBackslash(string path) =>
        path.EndsWith('\\') ? path : path + "\\";

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr data1;
        public IntPtr data2;
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint cProps);

        [PreserveSig]
        int GetAt(uint iProp, out PropertyKey pkey);

        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant pv);

        [PreserveSig]
        int SetValue(ref PropertyKey key, ref PropVariant pv);

        [PreserveSig]
        int Commit();
    }

    [DllImport("propsys.dll", CharSet = CharSet.Unicode)]
    private static extern int PSGetPropertyKeyFromName(string pszString, out PropertyKey pkey);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(
        string pszPath,
        IntPtr pbc,
        uint flags,
        ref Guid riid,
        out IPropertyStore? ppv);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);
}
