using System.Buffers.Binary;
using System.IO;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure.Windows;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class WindowsDetectionServiceTests
{
    private sealed class NullAppLogger : IAppLogger
    {
        public void Debug(string messageTemplate, params object?[] propertyValues) { }
        public void Information(string messageTemplate, params object?[] propertyValues) { }
        public void Warning(string messageTemplate, params object?[] propertyValues) { }
        public void Error(string messageTemplate, params object?[] propertyValues) { }
        public void Error(Exception? exception, string messageTemplate, params object?[] propertyValues) { }
        public void Fatal(Exception? exception, string messageTemplate, params object?[] propertyValues) { }
    }

    private sealed class StubStorageDiscoveryService(StorageDiscoveryResult result) : IStorageDiscoveryService
    {
        public Task<StorageDiscoveryResult> DiscoverStorageAsync(
            IProgress<WindowsDetectionProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new WindowsDetectionProgress { Percentage = 100, Stage = "Storage Discovery", Message = "Done" });
            return Task.FromResult(result);
        }
    }

    private sealed class StubCurrentWindowsRegistryReader(CurrentWindowsSnapshot snapshot) : ICurrentWindowsRegistryReader
    {
        public CurrentWindowsSnapshot ReadCurrentWindows() => snapshot;
    }

    private static string CreateTempRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), $"itshop-windetect-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void CreateValidOfflineWindowsLayout(
        string partitionRoot,
        string productName = "Windows 10 Pro",
        string edition = "Professional",
        string displayVersion = "23H2",
        string buildNumber = "22631",
        uint ubr = 4460,
        ushort peMachine = 0x8664,
        string installationType = "Client")
    {
        var winDir = Path.Combine(partitionRoot, "Windows");
        var sys32 = Path.Combine(winDir, "System32");
        var config = Path.Combine(sys32, "Config");
        var driverStore = Path.Combine(sys32, "DriverStore", "FileRepository");
        var inf = Path.Combine(winDir, "INF");

        Directory.CreateDirectory(config);
        Directory.CreateDirectory(driverStore);
        Directory.CreateDirectory(inf);

        SyntheticRegistryHiveBuilder.WriteSoftwareHive(
            Path.Combine(config, "SOFTWARE"),
            new Dictionary<string, object>
            {
                ["ProductName"] = productName,
                ["EditionID"] = edition,
                ["DisplayVersion"] = displayVersion,
                ["CurrentBuildNumber"] = buildNumber,
                ["UBR"] = ubr,
                ["CurrentMajorVersionNumber"] = 10u,
                ["CurrentMinorVersionNumber"] = 0u,
                ["InstallationType"] = installationType
            });

        File.WriteAllBytes(Path.Combine(config, "SYSTEM"), [0x72, 0x65, 0x67, 0x66]);
        WriteSyntheticPeBinary(Path.Combine(sys32, "ntoskrnl.exe"), peMachine);
    }

    private static void WriteSyntheticPeBinary(string path, ushort machine)
    {
        var data = new byte[128];
        data[0] = (byte)'M';
        data[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x3C, 4), 0x40);
        data[0x40] = (byte)'P';
        data[0x41] = (byte)'E';
        data[0x42] = 0;
        data[0x43] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x44, 2), machine);
        File.WriteAllBytes(path, data);
    }

    [Fact]
    public async Task DetectAllAsync_SeparatesLiveWinPeFromOfflineWindowsOnDisk()
    {
        var tempRoot = CreateTempRoot();
        try
        {
            var liveWinPeRoot = Path.Combine(tempRoot, "DiskX");
            var offlineTargetRoot = Path.Combine(tempRoot, "DiskC");
            Directory.CreateDirectory(Path.Combine(liveWinPeRoot, "Windows", "System32"));
            CreateValidOfflineWindowsLayout(offlineTargetRoot, buildNumber: "22631", ubr: 4460, peMachine: 0x8664);

            var partitions = new[]
            {
                new StoragePartition
                {
                    Id = "winpe-x",
                    DiskNumber = 0,
                    PartitionNumber = 1,
                    DriveLetter = "X:",
                    RootPath = liveWinPeRoot,
                    IsAccessible = true
                },
                new StoragePartition
                {
                    Id = "offline-c",
                    DiskNumber = 1,
                    PartitionNumber = 2,
                    DriveLetter = "C:",
                    RootPath = offlineTargetRoot,
                    IsAccessible = true
                }
            };

            var service = new WindowsDetectionService(
                new StubStorageDiscoveryService(new StorageDiscoveryResult { Partitions = partitions }),
                new StubCurrentWindowsRegistryReader(new CurrentWindowsSnapshot
                {
                    IsSupportedPlatform = true,
                    WindowsDirectory = Path.Combine(liveWinPeRoot, "Windows"),
                    SystemDirectory = Path.Combine(liveWinPeRoot, "Windows", "System32"),
                    SystemDrive = "X:",
                    ProductName = "Windows 10 Enterprise",
                    EditionId = "WindowsPE",
                    CurrentBuildNumber = "22621",
                    MajorVersion = 10,
                    MinorVersion = 0,
                    Architecture = "x64",
                    InstallationType = "WindowsPE",
                    IsWinPE = true
                }),
                new OfflineRegistryHiveReader(),
                new PeMetadataReader(),
                new NullAppLogger());

            var result = await service.DetectAllAsync();

            Assert.NotNull(result.CurrentInstallation);
            Assert.True(result.CurrentInstallation!.IsCurrentWindows);
            Assert.True(result.CurrentInstallation.SystemInfo.IsWinPE);
            Assert.Equal("X:", result.CurrentInstallation.SystemInfo.SystemDrive);

            var offline = Assert.Single(result.OfflineInstallations);
            Assert.False(offline.IsCurrentWindows);
            Assert.Equal(WindowsDetectionConfidence.ValidInstallation, offline.Confidence);
            Assert.Equal("Windows 11 Pro", offline.SystemInfo.ProductName);
            Assert.Equal("23H2", offline.SystemInfo.DisplayVersion);
            Assert.Equal("22631.4460", offline.SystemInfo.BuildNumber);
            Assert.Equal("x64", offline.SystemInfo.Architecture);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task DetectOfflineWindowsAsync_ClassifiesValidIncompleteMissingHivesCorruptMetadataSetupMediaAndRecovery()
    {
        var tempRoot = CreateTempRoot();
        try
        {
            // Scenario 2: Valid ARM64 offline OS
            var validArmRoot = Path.Combine(tempRoot, "ValidArm");
            CreateValidOfflineWindowsLayout(validArmRoot, productName: "Windows 10 Pro", buildNumber: "26100", ubr: 1742, peMachine: 0xAA64);

            // Scenario 4: Folder containing ONLY an empty Windows directory without System32/Config/INF
            var emptyWindowsOnlyRoot = Path.Combine(tempRoot, "EmptyWinOnly");
            Directory.CreateDirectory(Path.Combine(emptyWindowsOnlyRoot, "Windows"));

            // Scenario 8: Windows\System32\Config exists, but SOFTWARE hive missing (only SYSTEM present)
            var missingSoftwareRoot = Path.Combine(tempRoot, "MissingSoftware");
            Directory.CreateDirectory(Path.Combine(missingSoftwareRoot, "Windows", "System32", "Config"));
            File.WriteAllBytes(Path.Combine(missingSoftwareRoot, "Windows", "System32", "Config", "SYSTEM"), [0x72, 0x65, 0x67, 0x66]);

            // Scenario 9: Corrupted SOFTWARE hive metadata
            var corruptHiveRoot = Path.Combine(tempRoot, "CorruptHive");
            Directory.CreateDirectory(Path.Combine(corruptHiveRoot, "Windows", "System32", "Config"));
            File.WriteAllBytes(Path.Combine(corruptHiveRoot, "Windows", "System32", "Config", "SYSTEM"), [0x72, 0x65, 0x67, 0x66]);
            File.WriteAllBytes(Path.Combine(corruptHiveRoot, "Windows", "System32", "Config", "SOFTWARE"), new byte[5000]);

            // Setup media (sources\install.wim + setup.exe)
            var setupMediaRoot = Path.Combine(tempRoot, "SetupUsb");
            Directory.CreateDirectory(Path.Combine(setupMediaRoot, "sources"));
            Directory.CreateDirectory(Path.Combine(setupMediaRoot, "Windows", "System32"));
            File.WriteAllBytes(Path.Combine(setupMediaRoot, "sources", "install.wim"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(setupMediaRoot, "setup.exe"), [1, 2, 3]);

            // Recovery partition (Recovery\WindowsRE\winre.wim)
            var recoveryRoot = Path.Combine(tempRoot, "RecoveryPart");
            Directory.CreateDirectory(Path.Combine(recoveryRoot, "Recovery", "WindowsRE"));
            File.WriteAllBytes(Path.Combine(recoveryRoot, "Recovery", "WindowsRE", "winre.wim"), [1, 2, 3]);

            var partitions = new[]
            {
                new StoragePartition { Id = "p-valid", DriveLetter = "D:", RootPath = validArmRoot, IsAccessible = true },
                new StoragePartition { Id = "p-emptywin", DriveLetter = "E:", RootPath = emptyWindowsOnlyRoot, IsAccessible = true },
                new StoragePartition { Id = "p-missinghive", DriveLetter = "F:", RootPath = missingSoftwareRoot, IsAccessible = true },
                new StoragePartition { Id = "p-corrupt", DriveLetter = "G:", RootPath = corruptHiveRoot, IsAccessible = true },
                new StoragePartition { Id = "p-setup", DriveLetter = "H:", RootPath = setupMediaRoot, IsAccessible = true },
                new StoragePartition { Id = "p-recovery", DriveLetter = string.Empty, RootPath = recoveryRoot, IsAccessible = true },
                new StoragePartition { Id = "p-inaccessible", DriveLetter = string.Empty, RootPath = string.Empty, IsAccessible = false, AccessibilityNote = "Access denied" }
            };

            var service = new WindowsDetectionService(
                new StubStorageDiscoveryService(new StorageDiscoveryResult()),
                new StubCurrentWindowsRegistryReader(new CurrentWindowsSnapshot { IsSupportedPlatform = false }),
                new OfflineRegistryHiveReader(),
                new PeMetadataReader(),
                new NullAppLogger());

            var results = await service.DetectOfflineWindowsAsync(partitions);

            var valid = results.Single(r => r.PartitionId == "p-valid");
            Assert.Equal(WindowsDetectionConfidence.ValidInstallation, valid.Confidence);
            Assert.Equal("ARM64", valid.SystemInfo.Architecture);
            Assert.Equal("26100.1742", valid.SystemInfo.BuildNumber);

            var emptyWin = results.Single(r => r.PartitionId == "p-emptywin");
            Assert.Equal(WindowsDetectionConfidence.NotAWindowsInstallation, emptyWin.Confidence);
            Assert.False(emptyWin.IsUsable);

            var missingHive = results.Single(r => r.PartitionId == "p-missinghive");
            Assert.Equal(WindowsDetectionConfidence.PossibleInstallation, missingHive.Confidence);
            Assert.Contains("SOFTWARE", missingHive.ConfidenceReason);

            var corruptHive = results.Single(r => r.PartitionId == "p-corrupt");
            Assert.Equal(WindowsDetectionConfidence.PossibleInstallation, corruptHive.Confidence);
            Assert.Contains("metadata verification is incomplete", corruptHive.ConfidenceReason, StringComparison.OrdinalIgnoreCase);

            var setup = results.Single(r => r.PartitionId == "p-setup");
            Assert.Equal(WindowsDetectionConfidence.NotAWindowsInstallation, setup.Confidence);

            Assert.DoesNotContain(results, r => r.PartitionId == "p-recovery" || r.PartitionId == "p-inaccessible");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ValidateManualWindowsFolderAsync_SupportsNonCDriveRoot_AndRejectsInvalidOrMissingFolders()
    {
        var tempRoot = CreateTempRoot();
        try
        {
            var nonCRoot = Path.Combine(tempRoot, "DriveD");
            CreateValidOfflineWindowsLayout(nonCRoot, peMachine: 0x014C); // x86

            var randomFolder = Path.Combine(tempRoot, "NotWindows");
            Directory.CreateDirectory(randomFolder);

            var service = new WindowsDetectionService(
                new StubStorageDiscoveryService(new StorageDiscoveryResult()),
                new StubCurrentWindowsRegistryReader(new CurrentWindowsSnapshot { IsSupportedPlatform = false }),
                new OfflineRegistryHiveReader(),
                new PeMetadataReader(),
                new NullAppLogger());

            var fromRoot = await service.ValidateManualWindowsFolderAsync(nonCRoot);
            Assert.Equal(WindowsDetectionConfidence.ValidInstallation, fromRoot.Confidence);
            Assert.Equal("x86", fromRoot.SystemInfo.Architecture);
            Assert.True(fromRoot.IsManualSelection);

            var invalid = await service.ValidateManualWindowsFolderAsync(randomFolder);
            Assert.Equal(WindowsDetectionConfidence.NotAWindowsInstallation, invalid.Confidence);
            Assert.Equal(randomFolder, invalid.SystemInfo.WindowsDirectory);

            var missingPath = Path.Combine(tempRoot, "DoesNotExist");
            var missing = await service.ValidateManualWindowsFolderAsync(missingPath);
            Assert.Equal(WindowsDetectionConfidence.Unavailable, missing.Confidence);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task DetectAllAsync_ReturnsCancelledResultWhenTokenIsCancelled()
    {
        var service = new WindowsDetectionService(
            new StubStorageDiscoveryService(new StorageDiscoveryResult()),
            new StubCurrentWindowsRegistryReader(new CurrentWindowsSnapshot { IsSupportedPlatform = false }),
            new OfflineRegistryHiveReader(),
            new PeMetadataReader(),
            new NullAppLogger());

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await service.DetectAllAsync(cancellationToken: cts.Token);
        Assert.True(result.WasCancelled);
    }
}
