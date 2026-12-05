using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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

    private sealed class StubMachineModelResolver(string? onlineModel = null, string? offlineModel = null) : IMachineModelResolver
    {
        public string ResolveComputerModelFolderName(WindowsInstallation target, string? overrideModel = null)
        {
            if (!string.IsNullOrWhiteSpace(overrideModel))
            {
                return overrideModel;
            }

            return target.IsCurrentWindows
                ? (onlineModel ?? "ASUS_ROG_STRIX_G15")
                : (offlineModel ?? "Offline_Windows");
        }
    }

    private static DriverExtractionService CreateService(
        IOnlinePackageResolver? onlineResolver = null,
        IDiskSpaceProvider? diskSpace = null,
        IMachineModelResolver? modelResolver = null)
    {
        return new DriverExtractionService(
            onlineResolver ?? new RecordingOnlinePackageResolver(),
            new DriverPackageVerifier(),
            diskSpace ?? new StubDiskSpaceProvider(),
            modelResolver ?? new StubMachineModelResolver(),
            new JsonBackupManifestWriter(),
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

        var expectedNestedDll = Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display", "nv_dispwi.inf_amd64_1111", "x64", "nvd3dumx.dll");
        Assert.True(File.Exists(expectedNestedDll));
        Assert.True(File.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "Backup_Info", "Manifest.json")));
        Assert.Equal(3, result.CategoryCount);
        Assert.Equal(3, result.VerifiedCount);
        Assert.Equal(0, result.IncompleteCount);

        // Only folders for extracted categories + Backup_Info should exist
        var topLevelDirs = Directory.GetDirectories(Path.Combine(destDir, "ASUS_ROG_STRIX_G15"))
            .Select(d => Path.GetFileName(d) ?? string.Empty)
            .OrderBy(n => n)
            .ToArray();
        Assert.Equal<string>(["01 - Display", "02 - Net", "03 - Audio", "Backup_Info"], topLevelDirs);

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
        Assert.True(Directory.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "02 - Net", "netwtw08.inf_amd64_2222")));
        Assert.False(Directory.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display")));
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
        Assert.True(File.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "03 - Audio", "hdxrt.inf_amd64_3333", "rtkvhd64.sys")));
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
        var service = CreateService(onlineResolver: onlineResolver, modelResolver: new StubMachineModelResolver(offlineModel: "Offline_Windows"));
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
        Assert.Equal("Offline_Windows", result.ComputerModelName);
        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(4, result.SucceededCount);
        Assert.True(File.Exists(Path.Combine(destDir, "Offline_Windows", "06 - System", "oem55", "offline55.sys")));
        Assert.True(File.Exists(Path.Combine(destDir, "Offline_Windows", "06 - System", "oem55", "offline55.cat")));
    }

    // Test 6: Extract when destination already contains files
    [Fact]
    public async Task ExtractDriversAsync_ExistingDestination_RespectsFailSkipAndOverwritePolicies()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("ConflictWin");
        var destDir = Path.Combine(_rootDir, "ExportConflict");
        var existingPkgDir = Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display", "nv_dispwi.inf_amd64_1111");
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

    // Phase 5 Refinement Tests 3, 4, 6, 7: Package deduplication, multi-device merging, Manifest.json & SHA-256 verification
    [Fact]
    public async Task ExtractDriversAsync_DuplicatePackagesForMultipleDevices_DeduplicatesPhysicallyAndMergesManifest()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("DedupWin");
        var displayPkgDir = packages[0].PackageLocation;

        // Second device entry referencing the EXACT SAME physical DriverStore package
        var secondDisplayDevice = new DriverPackageInfo
        {
            Id = "disp-2-duplicate",
            DriverName = "NVIDIA GeForce RTX HDMI Audio Bridge",
            InfName = "oem1.inf",
            OriginalInfName = "nv_dispwi.inf",
            PublishedInfName = "oem1.inf",
            ManufacturerName = "NVIDIA",
            ProviderName = "NVIDIA",
            Category = DriverPackageCategory.Display,
            InfPath = Path.Combine(displayPkgDir, "nv_dispwi.inf"),
            PackageSource = "DriverStore",
            PackageLocation = displayPkgDir,
            CatalogFile = "nv.cat",
            HardwareIds = ["PCI\\VEN_10DE&DEV_2520", "HDAUDIO\\FUNC_01&VEN_10DE"],
            DeviceDescriptions = ["NVIDIA GeForce RTX 3060 Laptop GPU", "NVIDIA High Definition Audio"],
            SizeBytes = 120,
            Status = DriverPackageStatus.Extractable
        };

        var primaryDisplay = packages[0] with
        {
            HardwareIds = ["PCI\\VEN_10DE&DEV_2520"],
            DeviceDescriptions = ["NVIDIA GeForce RTX 3060 Laptop GPU"]
        };

        var destDir = Path.Combine(_rootDir, "ExportDedup");
        var service = CreateService();
        var result = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [primaryDisplay, secondDisplayDevice],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir,
            VerifyExtractedFiles = true
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(2, result.TotalRequested);
        Assert.Equal(1, result.UniquePackagesCount);
        Assert.Equal(1, result.DuplicatePackagesAvoided);
        Assert.Equal(1, result.SucceededCount);
        Assert.Equal(2, result.AssociatedDevicesCount);

        Assert.True(File.Exists(result.ManifestPath));
        var manifestJson = await File.ReadAllTextAsync(result.ManifestPath);
        var manifest = JsonSerializer.Deserialize<DriverBackupManifest>(
            manifestJson,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(manifest);
        Assert.Equal("ASUS_ROG_STRIX_G15", manifest.ComputerModel);
        Assert.Single(manifest.Packages);
        var entry = manifest.Packages[0];
        Assert.Equal("01 - Display", entry.CategoryFolder);
        Assert.Contains("PCI\\VEN_10DE&DEV_2520", entry.AssociatedHardwareIds);
        Assert.Contains("HDAUDIO\\FUNC_01&VEN_10DE", entry.AssociatedHardwareIds);
        Assert.Contains("NVIDIA High Definition Audio", entry.AssociatedDeviceDescriptions);
        Assert.Equal(4, entry.FileHashes.Count);

        // Verify SHA-256 recorded in Manifest.json matches actual extracted file on disk
        foreach (var hashInfo in entry.FileHashes)
        {
            var extractedFile = Path.Combine(result.BackupRootPath, entry.PackageDirectory, hashInfo.RelativePath);
            Assert.True(File.Exists(extractedFile));
            var actualSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(extractedFile)));
            Assert.Equal(actualSha256, hashInfo.Sha256);
        }
    }

    // Phase 5 Refinement Test 6 (incremental merge): Adding another category preserves earlier backups & manifest entries
    [Fact]
    public async Task ExtractDriversAsync_IncrementalBackup_PreservesEarlierCategoriesInManifest()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("IncrementalWin");
        var destDir = Path.Combine(_rootDir, "ExportIncremental");
        var service = CreateService();

        var firstRun = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir
        });
        Assert.Equal(OperationStatus.Success, firstRun.Status);

        var secondRun = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[1]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir
        });
        Assert.Equal(OperationStatus.Success, secondRun.Status);

        var manifestJson = await File.ReadAllTextAsync(secondRun.ManifestPath);
        var manifest = JsonSerializer.Deserialize<DriverBackupManifest>(
            manifestJson,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(manifest);
        Assert.Equal(2, manifest.Packages.Count);
        Assert.Contains(manifest.Packages, p => p.CategoryFolder == "01 - Display");
        Assert.Contains(manifest.Packages, p => p.CategoryFolder == "02 - Net");
        Assert.Contains(manifest.Categories, c => c.Category == DriverPackageCategory.Display && c.CategoryFolder == "01 - Display");
        Assert.Contains(manifest.Categories, c => c.Category == DriverPackageCategory.Network && c.CategoryFolder == "02 - Net");
        Assert.True(Directory.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display", "nv_dispwi.inf_amd64_1111")));
        Assert.True(Directory.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "02 - Net", "netwtw08.inf_amd64_2222")));
    }

    // Phase 5 Refinement Test 9: Package with missing metadata classifies cleanly to 16 - Other and extracts intact
    [Fact]
    public async Task ExtractDriversAsync_MissingMetadataPackage_ExtractsSafelyToOtherCategory()
    {
        var (winDir, _) = CreateSampleWindowsWithDrivers("MissingMetaWin");
        var repoDir = Path.Combine(winDir, "System32", "DriverStore", "FileRepository");
        var mysteryDir = Path.Combine(repoDir, "mystery.inf_amd64_9999");
        Directory.CreateDirectory(mysteryDir);
        File.WriteAllText(Path.Combine(mysteryDir, "mystery.inf"), "[Version]\nSignature=\"$WINDOWS NT$\"");
        File.WriteAllBytes(Path.Combine(mysteryDir, "mystery.sys"), [1, 3, 5, 7]);

        var missingMetaPkg = new DriverPackageInfo
        {
            Id = "mystery-1",
            DriverName = string.Empty,
            InfName = "mystery.inf",
            ManufacturerName = string.Empty,
            ProviderName = string.Empty,
            Version = string.Empty,
            Category = DriverPackageCategory.Unknown,
            InfPath = Path.Combine(mysteryDir, "mystery.inf"),
            PackageSource = "DriverStore",
            PackageLocation = mysteryDir,
            Status = DriverPackageStatus.Analyzed
        };

        var destDir = Path.Combine(_rootDir, "ExportMissingMeta");
        var service = CreateService();
        var result = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [missingMetaPkg],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(1, result.SucceededCount);
        Assert.True(File.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "16 - Other", "mystery.inf_amd64_9999", "mystery.sys")));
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
