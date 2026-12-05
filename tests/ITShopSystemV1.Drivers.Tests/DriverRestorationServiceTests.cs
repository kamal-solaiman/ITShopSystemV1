using System.IO;
using System.Text;
using System.Text.Json;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure.Drivers;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class DriverRestorationServiceTests : IDisposable
{
    private readonly string _rootDir;

    public DriverRestorationServiceTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), $"itshop-restore-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_rootDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootDir))
        {
            Directory.Delete(_rootDir, recursive: true);
        }
    }

    private sealed class NullAppLogger : IAppLogger
    {
        public void Debug(string messageTemplate, params object?[] propertyValues) { }
        public void Information(string messageTemplate, params object?[] propertyValues) { }
        public void Warning(string messageTemplate, params object?[] propertyValues) { }
        public void Error(string messageTemplate, params object?[] propertyValues) { }
        public void Error(Exception? exception, string messageTemplate, params object?[] propertyValues) { }
        public void Fatal(Exception? exception, string messageTemplate, params object?[] propertyValues) { }
    }

    private sealed class StubDiskSpaceProvider(long freeBytes = 100L * 1024 * 1024 * 1024) : IDiskSpaceProvider
    {
        public bool TryGetAvailableFreeSpace(string path, out long availableBytes)
        {
            availableBytes = freeBytes;
            return true;
        }
    }

    private sealed class StubBackupReader(DriverBackupDiscoveryResult result) : IDriverBackupReader
    {
        public Task<DriverBackupDiscoveryResult> ReadAndValidateAsync(
            string backupDirectoryPath,
            bool verifySha256 = true,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(result);
        }
    }

    private sealed class RecordingInstallExecutor : IDriverInstallCommandExecutor
    {
        public List<string> OnlineInfCalls { get; } = [];
        public List<(string ImageRoot, string InfPath)> OfflineCalls { get; } = [];
        public Func<string, DriverInstallCommandOutcome>? OnlineHandler { get; set; }
        public Func<string, string, DriverInstallCommandOutcome>? OfflineHandler { get; set; }

        public Task<DriverInstallCommandOutcome> InstallOnlinePackageAsync(
            string infPath,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OnlineInfCalls.Add(infPath);
            if (OnlineHandler is not null)
            {
                return Task.FromResult(OnlineHandler(infPath));
            }

            return Task.FromResult(new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.Installed,
                Method = "PnPUtil",
                ExitCode = 0,
                OutputText = "Driver package added and installed."
            });
        }

        public Task<DriverInstallCommandOutcome> AddOfflinePackageAsync(
            string offlineImageRoot,
            string infPath,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OfflineCalls.Add((offlineImageRoot, infPath));
            if (OfflineHandler is not null)
            {
                return Task.FromResult(OfflineHandler(offlineImageRoot, infPath));
            }

            return Task.FromResult(new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.AddedToOfflineImage,
                Method = "DISM",
                ExitCode = 0,
                OutputText = "The operation completed successfully."
            });
        }
    }

    private string CreateDummyInf(string fileName)
    {
        var dir = Path.Combine(_rootDir, "backup", Path.GetFileNameWithoutExtension(fileName));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        File.WriteAllText(path, "[Version]\nSignature=\"$WINDOWS NT$\"\n");
        return path;
    }

    private (WindowsInstallation OnlineWin, WindowsInstallation OfflineWin, string OfflineRoot) CreateWindowsTargets()
    {
        var onlineDir = Path.Combine(_rootDir, "LiveWin", "Windows");
        Directory.CreateDirectory(Path.Combine(onlineDir, "System32"));

        var offlineRoot = Path.Combine(_rootDir, "OfflineDrive");
        var offlineDir = Path.Combine(offlineRoot, "Windows");
        Directory.CreateDirectory(Path.Combine(offlineDir, "System32"));

        var online = new WindowsInstallation
        {
            Id = "online-win",
            IsCurrentWindows = true,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            SystemInfo = new WindowsSystemInformation
            {
                ProductName = "Windows 11 Pro",
                Architecture = "x64",
                WindowsDirectory = onlineDir,
                SystemDirectory = Path.Combine(onlineDir, "System32"),
                InstallationPath = onlineDir
            }
        };

        var offline = new WindowsInstallation
        {
            Id = "offline-win",
            IsCurrentWindows = false,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            SystemInfo = new WindowsSystemInformation
            {
                ProductName = "Windows 11 Enterprise",
                Architecture = "x64",
                WindowsDirectory = offlineDir,
                SystemDirectory = Path.Combine(offlineDir, "System32"),
                InstallationPath = offlineDir
            }
        };

        return (online, offline, offlineRoot);
    }

    private DriverBackupDiscoveryResult CreateDiscovery(params BackupDiscoveryPackage[] packages) => new()
    {
        BackupRootPath = Path.Combine(_rootDir, "backup"),
        ValidationStatus = BackupValidationStatus.Valid,
        ValidationSummary = "Backup valid.",
        Packages = packages,
        UniquePackagesCount = packages.Length,
        VerifiedPackagesCount = packages.Count(p => p.IsVerified)
    };

    private BackupDiscoveryPackage MakePkg(
        string id,
        string infName,
        DriverPackageCategory category = DriverPackageCategory.Display,
        string arch = "x64",
        string version = "10.0.0.1",
        string signature = "Signed (Catalog Verified)",
        string[]? hwIds = null,
        string[]? deviceNames = null) => new()
        {
            PackageId = id,
            DriverName = $"{id} Driver",
            Provider = "Contoso",
            DriverClass = category.ToString(),
            Category = category,
            CategoryFolder = $"01 - {category}",
            OriginalInf = infName,
            InfPath = CreateDummyInf(infName),
            FullPackagePath = Path.Combine(_rootDir, "backup", Path.GetFileNameWithoutExtension(infName)),
            Architecture = arch,
            Version = version,
            DigitalSignature = signature,
            IsValidForRestoration = true,
            IsVerified = true,
            AssociatedHardwareIds = hwIds ?? [@"PCI\VEN_1234&DEV_5678"],
            AssociatedDeviceDescriptions = deviceNames ?? ["Contoso Device"]
        };

    [Fact]
    public async Task RestoreDriversAsync_OnlineTarget_UsesOnlinePnPUtilAndReportsInstalled()
    {
        var (online, _, _) = CreateWindowsTargets();
        var pkg = MakePkg("pkg-gpu", "gpu.inf");
        var executor = new RecordingInstallExecutor();
        var service = new DriverRestorationService(
            new StubBackupReader(CreateDiscovery(pkg)),
            new DriverCompatibilityChecker(),
            executor,
            new StubDiskSpaceProvider(),
            new NullAppLogger());

        var result = await service.RestoreDriversAsync(new DriverRestorationOptions
        {
            BackupRootPath = Path.Combine(_rootDir, "backup"),
            TargetWindows = online,
            Mode = DriverRestorationMode.All
        });

        Assert.Equal(OperationStatus.Success, result.OverallStatus);
        Assert.True(result.IsOnlineTarget);
        Assert.Equal(1, result.InstalledCount);
        Assert.Equal(0, result.AddedToOfflineImageCount);
        Assert.Single(executor.OnlineInfCalls);
        Assert.Empty(executor.OfflineCalls);
        Assert.Equal(DriverPackageRestorationStatus.Installed, result.PackageResults[0].Status);
    }

    [Fact]
    public async Task RestoreDriversAsync_OfflineTarget_UsesOfflineDismForExactTargetRootAndNeverCallsOnline()
    {
        var (_, offline, offlineRoot) = CreateWindowsTargets();
        var pkg = MakePkg("pkg-net", "net.inf", DriverPackageCategory.Network);
        var executor = new RecordingInstallExecutor();
        var service = new DriverRestorationService(
            new StubBackupReader(CreateDiscovery(pkg)),
            new DriverCompatibilityChecker(),
            executor,
            new StubDiskSpaceProvider(),
            new NullAppLogger());

        var result = await service.RestoreDriversAsync(new DriverRestorationOptions
        {
            BackupRootPath = Path.Combine(_rootDir, "backup"),
            TargetWindows = offline,
            Mode = DriverRestorationMode.All
        });

        Assert.Equal(OperationStatus.Success, result.OverallStatus);
        Assert.False(result.IsOnlineTarget);
        Assert.Equal(0, result.InstalledCount);
        Assert.Equal(1, result.AddedToOfflineImageCount);
        Assert.Empty(executor.OnlineInfCalls);
        var call = Assert.Single(executor.OfflineCalls);
        Assert.Equal(Path.GetFullPath(offlineRoot), Path.GetFullPath(call.ImageRoot));
        Assert.Equal(DriverPackageRestorationStatus.AddedToOfflineImage, result.PackageResults[0].Status);
    }

    [Fact]
    public async Task RestoreDriversAsync_RestoreAllSkipsIncompatiblePackagesAndInstallsEligibleOnes()
    {
        var (online, _, _) = CreateWindowsTargets();
        var compatiblePkg = MakePkg("pkg-ok", "ok.inf", arch: "x64");
        var armPkg = MakePkg("pkg-arm", "arm.inf", arch: "ARM64");
        var executor = new RecordingInstallExecutor();
        var service = new DriverRestorationService(
            new StubBackupReader(CreateDiscovery(compatiblePkg, armPkg)),
            new DriverCompatibilityChecker(),
            executor,
            new StubDiskSpaceProvider(),
            new NullAppLogger());

        var result = await service.RestoreDriversAsync(new DriverRestorationOptions
        {
            BackupRootPath = Path.Combine(_rootDir, "backup"),
            TargetWindows = online,
            Mode = DriverRestorationMode.All
        });

        Assert.Equal(OperationStatus.PartialSuccess, result.OverallStatus);
        Assert.Equal(1, result.InstalledCount);
        Assert.Equal(1, result.SkippedCount);
        Assert.Single(executor.OnlineInfCalls);
        Assert.Equal(compatiblePkg.InfPath, executor.OnlineInfCalls[0]);
    }

    [Fact]
    public async Task RestoreDriversAsync_RestoreByCategory_InstallsOnlyMatchingCategory()
    {
        var (online, _, _) = CreateWindowsTargets();
        var gpuPkg = MakePkg("pkg-gpu", "gpu.inf", DriverPackageCategory.Display);
        var audioPkg = MakePkg("pkg-audio", "audio.inf", DriverPackageCategory.Audio);
        var executor = new RecordingInstallExecutor();
        var service = new DriverRestorationService(
            new StubBackupReader(CreateDiscovery(gpuPkg, audioPkg)),
            new DriverCompatibilityChecker(),
            executor,
            new StubDiskSpaceProvider(),
            new NullAppLogger());

        var result = await service.RestoreDriversAsync(new DriverRestorationOptions
        {
            BackupRootPath = Path.Combine(_rootDir, "backup"),
            TargetWindows = online,
            Mode = DriverRestorationMode.ByCategory,
            CategoryFilter = DriverPackageCategory.Audio
        });

        Assert.Equal(OperationStatus.Success, result.OverallStatus);
        Assert.Equal(1, result.InstalledCount);
        Assert.Single(executor.OnlineInfCalls);
        Assert.Equal(audioPkg.InfPath, executor.OnlineInfCalls[0]);
    }

    [Fact]
    public async Task RestoreDriversAsync_RestoreByDevice_DeduplicatesSharedPackageAcrossDuplicateRecords()
    {
        var (online, _, _) = CreateWindowsTargets();
        var sharedPkgA = MakePkg(
            "pkg-chipset-1",
            "chipset.inf",
            DriverPackageCategory.Chipset,
            hwIds: [@"PCI\VEN_8086&DEV_0001"],
            deviceNames: ["Intel SMBus"]);
        var sharedPkgB = sharedPkgA with
        {
            PackageId = "pkg-chipset-2",
            AssociatedHardwareIds = [@"PCI\VEN_8086&DEV_0002"],
            AssociatedDeviceDescriptions = ["Intel Thermal"]
        };
        var unrelatedPkg = MakePkg("pkg-net", "net.inf", DriverPackageCategory.Network, hwIds: [@"PCI\VEN_10EC&DEV_8168"]);
        var executor = new RecordingInstallExecutor();
        var service = new DriverRestorationService(
            new StubBackupReader(CreateDiscovery(sharedPkgA, sharedPkgB, unrelatedPkg)),
            new DriverCompatibilityChecker(),
            executor,
            new StubDiskSpaceProvider(),
            new NullAppLogger());

        var result = await service.RestoreDriversAsync(new DriverRestorationOptions
        {
            BackupRootPath = Path.Combine(_rootDir, "backup"),
            TargetWindows = online,
            Mode = DriverRestorationMode.ByDevice,
            DeviceSearchFilter = @"PCI\VEN_8086"
        });

        Assert.Equal(1, result.InstalledCount);
        Assert.Single(executor.OnlineInfCalls);
        Assert.Equal(sharedPkgA.InfPath, executor.OnlineInfCalls[0]);
    }

    [Fact]
    public async Task RestoreDriversAsync_SkipOlderDriversEnabled_PreventsSilentDowngrade()
    {
        var (online, _, _) = CreateWindowsTargets();
        var olderPkg = MakePkg("pkg-old", "iigd_dch.inf", version: "31.0.101.5000", hwIds: [@"PCI\VEN_8086&DEV_9A49"]);
        var executor = new RecordingInstallExecutor();
        var service = new DriverRestorationService(
            new StubBackupReader(CreateDiscovery(olderPkg)),
            new DriverCompatibilityChecker(),
            executor,
            new StubDiskSpaceProvider(),
            new NullAppLogger());

        var result = await service.RestoreDriversAsync(new DriverRestorationOptions
        {
            BackupRootPath = Path.Combine(_rootDir, "backup"),
            TargetWindows = online,
            Mode = DriverRestorationMode.All,
            SkipOlderDrivers = true,
            ExistingInstalledPackages =
            [
                new DriverPackageInfo
                {
                    Id = "existing-1",
                    OriginalInfName = "iigd_dch.inf",
                    Version = "32.0.101.6000",
                    HardwareIds = [@"PCI\VEN_8086&DEV_9A49"]
                }
            ]
        });

        Assert.Equal(OperationStatus.Skipped, result.OverallStatus);
        Assert.Equal(1, result.SkippedCount);
        Assert.Empty(executor.OnlineInfCalls);
    }

    [Fact]
    public async Task RestoreDriversAsync_CancellationDuringExecution_StopsAndMarksWasCancelled()
    {
        var (online, _, _) = CreateWindowsTargets();
        var pkg1 = MakePkg("pkg-1", "d1.inf");
        var pkg2 = MakePkg("pkg-2", "d2.inf");
        using var cts = new CancellationTokenSource();

        var executor = new RecordingInstallExecutor
        {
            OnlineHandler = _ =>
            {
                cts.Cancel();
                return new DriverInstallCommandOutcome
                {
                    Status = DriverPackageRestorationStatus.Installed,
                    Method = "PnPUtil",
                    ExitCode = 0
                };
            }
        };

        var service = new DriverRestorationService(
            new StubBackupReader(CreateDiscovery(pkg1, pkg2)),
            new DriverCompatibilityChecker(),
            executor,
            new StubDiskSpaceProvider(),
            new NullAppLogger());

        var result = await service.RestoreDriversAsync(new DriverRestorationOptions
        {
            BackupRootPath = Path.Combine(_rootDir, "backup"),
            TargetWindows = online,
            Mode = DriverRestorationMode.All
        }, cancellationToken: cts.Token);

        Assert.True(result.WasCancelled);
        Assert.Single(executor.OnlineInfCalls);
        Assert.Equal(1, result.InstalledCount);
    }

    [Fact]
    public async Task RestoreDriversAsync_PartialFailureAndAttention_ReportsAccurateCountsAndExitCodes()
    {
        var (online, _, _) = CreateWindowsTargets();
        var pkg1 = MakePkg("pkg-1", "ok.inf");
        var pkg2 = MakePkg("pkg-2", "bad.inf");
        var pkg3 = MakePkg("pkg-3", "elev.inf");

        var executor = new RecordingInstallExecutor
        {
            OnlineHandler = inf =>
            {
                if (inf.EndsWith("bad.inf", StringComparison.OrdinalIgnoreCase))
                {
                    return new DriverInstallCommandOutcome
                    {
                        Status = DriverPackageRestorationStatus.Failed,
                        Method = "PnPUtil",
                        ExitCode = 1603,
                        ErrorText = "PnPUtil failed with exit code 1603."
                    };
                }

                if (inf.EndsWith("elev.inf", StringComparison.OrdinalIgnoreCase))
                {
                    return new DriverInstallCommandOutcome
                    {
                        Status = DriverPackageRestorationStatus.RequiresAttention,
                        Method = "PnPUtil",
                        ExitCode = 5,
                        ErrorText = "Access denied; administrator elevation required."
                    };
                }

                return new DriverInstallCommandOutcome
                {
                    Status = DriverPackageRestorationStatus.Installed,
                    Method = "PnPUtil",
                    ExitCode = 0
                };
            }
        };

        var service = new DriverRestorationService(
            new StubBackupReader(CreateDiscovery(pkg1, pkg2, pkg3)),
            new DriverCompatibilityChecker(),
            executor,
            new StubDiskSpaceProvider(),
            new NullAppLogger());

        var result = await service.RestoreDriversAsync(new DriverRestorationOptions
        {
            BackupRootPath = Path.Combine(_rootDir, "backup"),
            TargetWindows = online,
            Mode = DriverRestorationMode.All
        });

        Assert.Equal(OperationStatus.PartialSuccess, result.OverallStatus);
        Assert.Equal(1, result.InstalledCount);
        Assert.Equal(1, result.FailedCount);
        Assert.Equal(1, result.RequiresAttentionCount);
        Assert.Equal(1603, result.PackageResults.Single(r => r.PackageId == "pkg-2").WindowsExitCode);
        Assert.Equal(5, result.PackageResults.Single(r => r.PackageId == "pkg-3").WindowsExitCode);
    }
}
