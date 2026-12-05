using System.IO;
using System.Security.Cryptography;
using System.Text;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure.Drivers;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class DriverExtractionServiceTests : IDisposable
{
    private readonly string _rootDir;

    public DriverExtractionServiceTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), $"itshop-extract-tests-{Guid.NewGuid():N}");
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

    private sealed class RecordingOnlinePackageResolver(string? resolvedFolder = null) : IOnlinePackageResolver
    {
        public int CallCount { get; private set; }

        public bool TryResolveDriverStoreFolder(string infPath, out string packageFolder)
        {
            CallCount++;
            if (!string.IsNullOrWhiteSpace(resolvedFolder) && Directory.Exists(resolvedFolder))
            {
                packageFolder = resolvedFolder;
                return true;
            }

            packageFolder = string.Empty;
            return false;
        }
    }

    private sealed class StubDiskSpaceProvider(long? fixedFreeBytes = null) : IDiskSpaceProvider
    {
        public bool TryGetAvailableFreeSpace(string path, out long availableBytes)
        {
            if (fixedFreeBytes.HasValue)
            {
                availableBytes = fixedFreeBytes.Value;
                return true;
            }

            availableBytes = 100L * 1024 * 1024 * 1024; // 100 GB
            return true;
        }
    }

    private static DriverExtractionService CreateService(
        IOnlinePackageResolver? onlineResolver = null,
        IDiskSpaceProvider? diskSpace = null)
    {
        return new DriverExtractionService(
            onlineResolver ?? new RecordingOnlinePackageResolver(),
            new DriverPackageVerifier(),
            diskSpace ?? new StubDiskSpaceProvider(),
            new NullAppLogger());
    }

    private (string WinDir, List<DriverPackageInfo> Packages) CreateSampleWindowsWithDrivers(string folderName)
    {
        var winDir = Path.Combine(_rootDir, folderName);
        var repoDir = Path.Combine(winDir, "System32", "DriverStore", "FileRepository");
        var infDir = Path.Combine(winDir, "INF");
        var sysDriversDir = Path.Combine(winDir, "System32", "drivers");
        Directory.CreateDirectory(repoDir);
        Directory.CreateDirectory(infDir);
        Directory.CreateDirectory(sysDriversDir);

        var pkg1Dir = Path.Combine(repoDir, "nv_dispwi.inf_amd64_1111");
        Directory.CreateDirectory(Path.Combine(pkg1Dir, "x64"));
        File.WriteAllText(Path.Combine(pkg1Dir, "nv_dispwi.inf"), "[Version]\nClass=Display\nCatalogFile=nv.cat", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(pkg1Dir, "nv.cat"), [1, 2, 3, 4]);
        File.WriteAllBytes(Path.Combine(pkg1Dir, "nvlddmkm.sys"), [10, 20, 30, 40, 50]);
        File.WriteAllBytes(Path.Combine(pkg1Dir, "x64", "nvd3dumx.dll"), [60, 70, 80]);

        var pkg2Dir = Path.Combine(repoDir, "netwtw08.inf_amd64_2222");
        Directory.CreateDirectory(pkg2Dir);
        File.WriteAllText(Path.Combine(pkg2Dir, "netwtw08.inf"), "[Version]\nClass=Net\nCatalogFile=netwtw08.cat", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(pkg2Dir, "netwtw08.cat"), [5, 6, 7, 8]);
        File.WriteAllBytes(Path.Combine(pkg2Dir, "Netwtw08.sys"), [90, 100, 110]);

        var pkg3Dir = Path.Combine(repoDir, "hdxrt.inf_amd64_3333");
        Directory.CreateDirectory(pkg3Dir);
        File.WriteAllText(Path.Combine(pkg3Dir, "hdxrt.inf"), "[Version]\nClass=MEDIA\nCatalogFile=hdxrt.cat", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(pkg3Dir, "hdxrt.cat"), [9, 10, 11]);
        File.WriteAllBytes(Path.Combine(pkg3Dir, "rtkvhd64.sys"), [120, 130, 140]);

        var packages = new List<DriverPackageInfo>
        {
            new()
            {
                Id = "disp-1",
                DriverName = "NVIDIA GeForce RTX",
                InfName = "oem1.inf",
                OriginalInfName = "nv_dispwi.inf",
                PublishedInfName = "oem1.inf",
                ManufacturerName = "NVIDIA",
                ProviderName = "NVIDIA",
                Category = DriverPackageCategory.Display,
                InfPath = Path.Combine(pkg1Dir, "nv_dispwi.inf"),
                PackageSource = "DriverStore",
                PackageLocation = pkg1Dir,
                CatalogFile = "nv.cat",
                SizeBytes = 120,
                Status = DriverPackageStatus.Extractable
            },
            new()
            {
                Id = "net-1",
                DriverName = "Intel Wi-Fi 6E",
                InfName = "oem2.inf",
                OriginalInfName = "netwtw08.inf",
                PublishedInfName = "oem2.inf",
                ManufacturerName = "Intel",
                ProviderName = "Intel",
                Category = DriverPackageCategory.Network,
                InfPath = Path.Combine(pkg2Dir, "netwtw08.inf"),
                PackageSource = "DriverStore",
                PackageLocation = pkg2Dir,
                CatalogFile = "netwtw08.cat",
                SizeBytes = 100,
                Status = DriverPackageStatus.Extractable
            },
            new()
            {
                Id = "aud-1",
                DriverName = "Realtek Audio",
                InfName = "oem3.inf",
                OriginalInfName = "hdxrt.inf",
                PublishedInfName = "oem3.inf",
                ManufacturerName = "Realtek",
                ProviderName = "Realtek",
                Category = DriverPackageCategory.Audio,
                InfPath = Path.Combine(pkg3Dir, "hdxrt.inf"),
                PackageSource = "DriverStore",
                PackageLocation = pkg3Dir,
                CatalogFile = "hdxrt.cat",
                SizeBytes = 90,
                Status = DriverPackageStatus.Extractable
            }
        };

        return (winDir, packages);
    }

    private static WindowsInstallation BuildTarget(string winDir, bool isOnline) => new()
    {
        Id = isOnline ? "online" : "offline",
        IsCurrentWindows = isOnline,
        Confidence = WindowsDetectionConfidence.ValidInstallation,
        ConfidenceReason = "Valid test layout",
        SystemInfo = new WindowsSystemInformation
        {
            WindowsDirectory = winDir,
            SystemDirectory = Path.Combine(winDir, "System32"),
            InstallationPath = winDir
        }
    };

    // Tests 1, 5, 10, 11, 12: Extract all from running Windows, new destination, verify INF/SYS/CAT/subfolders, source unchanged
    [Fact]
    public async Task ExtractDriversAsync_AllOnline_PreservesHierarchySubfoldersAndSourceIntegrity()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("OnlineWin");
        var sourceSnapshot = SnapshotDirectory(winDir);
        var destDir = Path.Combine(_rootDir, "ExportOnline");

        var service = CreateService();
        var result = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = packages,
            Mode = DriverExtractionMode.All,
            DestinationRoot = destDir,
            PreservePackageStructure = true,
            VerifyExtractedFiles = true
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(3, result.SucceededCount);
        Assert.Equal(0, result.FailedCount);
        Assert.All(result.PackageResults, r =>
        {
            Assert.Equal(OperationStatus.Success, r.Status);
            Assert.True(r.VerifiedInfPresent);
            Assert.True(r.VerifiedCatPresent);
            Assert.True(r.VerifiedSysCount >= 1);
            Assert.True(r.Sha256Verified);
        });

        var expectedNestedDll = Path.Combine(destDir, "NVIDIA", "Display", "nv_dispwi.inf_amd64_1111", "x64", "nvd3dumx.dll");
        Assert.True(File.Exists(expectedNestedDll));

        // Confirm source Windows directory remained 100% unchanged
        Assert.Equal(sourceSnapshot, SnapshotDirectory(winDir));
    }

    // Test 2: Extract selected drivers
    [Fact]
    public async Task ExtractDriversAsync_SelectedMode_ExtractsOnlyRequestedSubset()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("SelectedWin");
        var destDir = Path.Combine(_rootDir, "ExportSelected");

        var service = CreateService();
        var result = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[1]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(1, result.SucceededCount);
        Assert.True(Directory.Exists(Path.Combine(destDir, "Intel", "Network", "netwtw08.inf_amd64_2222")));
        Assert.False(Directory.Exists(Path.Combine(destDir, "NVIDIA")));
    }

    // Test 3: Extract drivers by category
    [Fact]
    public async Task ExtractDriversAsync_ByCategoryMode_ExtractsOnlyMatchingCategory()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("CategoryWin");
        var destDir = Path.Combine(_rootDir, "ExportCategory");

        var service = CreateService();
        var result = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = packages,
            Mode = DriverExtractionMode.ByCategory,
            CategoryFilter = DriverPackageCategory.Audio,
            DestinationRoot = destDir
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(1, result.TotalRequested);
        Assert.Equal(1, result.SucceededCount);
        Assert.True(File.Exists(Path.Combine(destDir, "Realtek", "Audio", "hdxrt.inf_amd64_3333", "rtkvhd64.sys")));
    }

    // Test 4: Extract from Offline Windows (strictly isolated from Online resolver)
    [Fact]
    public async Task ExtractDriversAsync_OfflineTarget_NeverUsesOnlineResolver_AndResolvesOfflineStandaloneInf()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("OfflineWin");

        // Add a standalone offline INF + binary inside offline Windows\System32\drivers
        var offlineOemInf = Path.Combine(winDir, "INF", "oem55.inf");
        File.WriteAllText(offlineOemInf, "[Version]\nClass=System\nCatalogFile=offline55.cat");
        File.WriteAllBytes(Path.Combine(winDir, "INF", "offline55.cat"), [7, 7, 7]);
        File.WriteAllBytes(Path.Combine(winDir, "System32", "drivers", "offline55.sys"), [8, 8, 8, 8]);

        packages.Add(new DriverPackageInfo
        {
            Id = "offline-inf-55",
            DriverName = "Offline Standalone Driver",
            InfName = "oem55.inf",
            OriginalInfName = "oem55.inf",
            PublishedInfName = "oem55.inf",
            ManufacturerName = "Contoso",
            Category = DriverPackageCategory.System,
            InfPath = offlineOemInf,
            PackageSource = "Windows INF",
            PackageLocation = Path.Combine(winDir, "INF"),
            CatalogFile = "offline55.cat",
            IncludedFiles = ["oem55.inf", "offline55.sys"],
            SizeBytes = 64,
            Status = DriverPackageStatus.Analyzed
        });

        var onlineResolver = new RecordingOnlinePackageResolver();
        var service = CreateService(onlineResolver: onlineResolver);
        var destDir = Path.Combine(_rootDir, "ExportOffline");

        var result = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: false),
            Packages = packages,
            Mode = DriverExtractionMode.All,
            DestinationRoot = destDir
        });

        Assert.Equal(0, onlineResolver.CallCount);
        Assert.False(result.IsOnlineTarget);
        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(4, result.SucceededCount);
        Assert.True(File.Exists(Path.Combine(destDir, "Contoso", "System", "oem55", "offline55.sys")));
        Assert.True(File.Exists(Path.Combine(destDir, "Contoso", "System", "oem55", "offline55.cat")));
    }

    // Test 6: Extract when destination already contains files
    [Fact]
    public async Task ExtractDriversAsync_ExistingDestination_RespectsFailSkipAndOverwritePolicies()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("ConflictWin");
        var destDir = Path.Combine(_rootDir, "ExportConflict");
        var existingPkgDir = Path.Combine(destDir, "NVIDIA", "Display", "nv_dispwi.inf_amd64_1111");
        Directory.CreateDirectory(existingPkgDir);
        var sentinelFile = Path.Combine(existingPkgDir, "nv_dispwi.inf");
        File.WriteAllText(sentinelFile, "EXISTING_SENTINEL");

        var service = CreateService();
        var baseRequest = new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir
        };

        var conflicts = service.DetectExistingConflicts(baseRequest);
        Assert.Single(conflicts);

        // FailIfExists leaves existing file untouched and fails package
        var failRes = await service.ExtractDriversAsync(baseRequest with { ExistingBehavior = ExistingDestinationBehavior.FailIfExists });
        Assert.Equal(OperationStatus.Failed, failRes.Status);
        Assert.Equal("EXISTING_SENTINEL", File.ReadAllText(sentinelFile));

        // SkipExisting leaves existing file untouched and skips package
        var skipRes = await service.ExtractDriversAsync(baseRequest with { ExistingBehavior = ExistingDestinationBehavior.SkipExisting });
        Assert.Equal(OperationStatus.Skipped, skipRes.Status);
        Assert.Equal(1, skipRes.SkippedCount);
        Assert.Equal("EXISTING_SENTINEL", File.ReadAllText(sentinelFile));

        // OverwriteExisting replaces and verifies package
        var overwriteRes = await service.ExtractDriversAsync(baseRequest with { ExistingBehavior = ExistingDestinationBehavior.OverwriteExisting });
        Assert.Equal(OperationStatus.Success, overwriteRes.Status);
        Assert.NotEqual("EXISTING_SENTINEL", File.ReadAllText(sentinelFile));
    }

    // Test 7: Handle inaccessible / missing source driver packages
    [Fact]
    public async Task ExtractDriversAsync_MissingSourcePackage_ReportsFailureWithoutBreakingValidPackages()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("MissingPkgWin");
        packages.Add(new DriverPackageInfo
        {
            Id = "missing-pkg",
            DriverName = "Missing Package",
            InfName = "oem99.inf",
            ManufacturerName = "MissingVendor",
            Category = DriverPackageCategory.Other,
            PackageSource = "DriverStore",
            PackageLocation = Path.Combine(winDir, "System32", "DriverStore", "FileRepository", "does_not_exist"),
            Status = DriverPackageStatus.Extractable
        });

        var destDir = Path.Combine(_rootDir, "ExportPartial");
        var service = CreateService();
        var result = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = packages,
            Mode = DriverExtractionMode.All,
            DestinationRoot = destDir
        });

        Assert.Equal(OperationStatus.PartialSuccess, result.Status);
        Assert.Equal(3, result.SucceededCount);
        Assert.Equal(1, result.FailedCount);
        Assert.NotEmpty(result.Errors);
    }

    // Test 8: Handle insufficient disk space
    [Fact]
    public async Task ExtractDriversAsync_InsufficientDiskSpace_FailsBeforeWriting()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("LowSpaceWin");
        var destDir = Path.Combine(_rootDir, "ExportLowSpace");

        var service = CreateService(diskSpace: new StubDiskSpaceProvider(fixedFreeBytes: 10));
        var result = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = packages,
            Mode = DriverExtractionMode.All,
            DestinationRoot = destDir
        });

        Assert.Equal(OperationStatus.Failed, result.Status);
        Assert.Contains("Insufficient", result.SummaryMessage);
        Assert.False(Directory.Exists(destDir));
    }

    // Test 9: Cancel an active extraction cleanly
    [Fact]
    public async Task ExtractDriversAsync_WhenCancelled_StopsAndSetsCancelledStatus()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("CancelExtractWin");
        var destDir = Path.Combine(_rootDir, "ExportCancel");

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var service = CreateService();
        var result = await service.ExtractDriversAsync(
            new DriverExtractionRequest
            {
                TargetWindows = BuildTarget(winDir, isOnline: true),
                Packages = packages,
                Mode = DriverExtractionMode.All,
                DestinationRoot = destDir
            },
            cancellationToken: cts.Token);

        Assert.True(result.WasCancelled);
        Assert.Equal(OperationStatus.Cancelled, result.Status);
    }

    private static string SnapshotDirectory(string dir)
    {
        var entries = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Select(f =>
            {
                var rel = Path.GetRelativePath(dir, f);
                var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));
                return $"{rel}:{hash}";
            });

        return string.Join("|", entries);
    }
}
