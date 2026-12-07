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

    // ---- Fix 5: inbox packages are excluded when requested ----
    [Fact]
    public async Task ExtractDriversAsync_ExcludeInboxPackages_SkipsInboxAndReportsWarning()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("InboxWin");
        var destDir = Path.Combine(_rootDir, "ExportInbox");
        var service = CreateService();

        var result = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0] with { IsInbox = true }, packages[1]],
            Mode = DriverExtractionMode.All,
            DestinationRoot = destDir,
            ExcludeInboxPackages = true
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(1, result.SucceededCount);
        Assert.False(Directory.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display", "nv_dispwi.inf_amd64_1111")));
        Assert.True(Directory.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "02 - Net", "netwtw08.inf_amd64_2222")));
        Assert.Contains(result.Warnings, w => w.Contains("inbox", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Fix 4: a metadata/parse failure must not block copying a healthy DriverStore folder ----
    [Fact]
    public async Task ExtractDriversAsync_FailedAnalysisDriverStorePackage_StillExtractsFolder()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("FailedAnalysisWin");
        var destDir = Path.Combine(_rootDir, "ExportFailedAnalysis");
        var service = CreateService();

        var result = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0] with { Status = DriverPackageStatus.FailedAnalysis, StatusReason = "INF parse error" }],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        var pkgResult = Assert.Single(result.PackageResults);
        Assert.Contains("metadata", pkgResult.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display", "nv_dispwi.inf_amd64_1111", "nvlddmkm.sys")));
    }

    [Fact]
    public async Task ExtractDriversAsync_FailedAnalysisWithoutInf_IsStillSkipped()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("FailedNoInfWin");
        var emptyDir = Path.Combine(winDir, "System32", "DriverStore", "FileRepository", "noinf.inf_amd64_0000");
        Directory.CreateDirectory(emptyDir);
        File.WriteAllBytes(Path.Combine(emptyDir, "only.sys"), [1]);

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages =
            [
                packages[0] with
                {
                    Id = "noinf",
                    InfPath = string.Empty,
                    PackageLocation = emptyDir,
                    Status = DriverPackageStatus.FailedAnalysis,
                    StatusReason = "Package folder contains no .inf setup file."
                }
            ],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = Path.Combine(_rootDir, "ExportFailedNoInf")
        });

        Assert.Equal(OperationStatus.Skipped, result.Status);
        Assert.Equal(1, result.SkippedCount);
    }

    // ---- Fix 2: overwrite swaps whole folders (no stale files, no leftovers) ----
    [Fact]
    public async Task ExtractDriversAsync_Overwrite_RemovesStaleFilesAndLeavesNoStagingFolders()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("OverwriteCleanWin");
        var destDir = Path.Combine(_rootDir, "ExportOverwriteClean");
        var categoryDir = Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display");
        var existingPkgDir = Path.Combine(categoryDir, "nv_dispwi.inf_amd64_1111");
        Directory.CreateDirectory(existingPkgDir);
        File.WriteAllText(Path.Combine(existingPkgDir, "stale_from_old_version.sys"), "STALE");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir,
            ExistingBehavior = ExistingDestinationBehavior.OverwriteExisting
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.False(File.Exists(Path.Combine(existingPkgDir, "stale_from_old_version.sys")));
        Assert.True(File.Exists(Path.Combine(existingPkgDir, "nvlddmkm.sys")));
        Assert.Empty(Directory.EnumerateDirectories(categoryDir, "*.itshop_tmp"));
        Assert.Empty(Directory.EnumerateDirectories(categoryDir, "*.itshop_old"));
    }

    [Fact]
    public async Task ExtractDriversAsync_SkipExisting_ReextractsHalfCopiedDestination()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("HalfCopiedWin");
        var destDir = Path.Combine(_rootDir, "ExportHalfCopied");
        var existingPkgDir = Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display", "nv_dispwi.inf_amd64_1111");
        Directory.CreateDirectory(existingPkgDir);
        // Typical leftover of an interrupted copy: only a temp part file, no INF.
        File.WriteAllText(Path.Combine(existingPkgDir, "nvlddmkm.sys.itshop_part"), "PARTIAL");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir,
            ExistingBehavior = ExistingDestinationBehavior.SkipExisting
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.True(File.Exists(Path.Combine(existingPkgDir, "nv_dispwi.inf")));
        Assert.False(File.Exists(Path.Combine(existingPkgDir, "nvlddmkm.sys.itshop_part")));
    }

    [Fact]
    public async Task ExtractDriversAsync_InterruptedReplacement_RestoresPreviousPackage()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("RecoverWin");
        var destDir = Path.Combine(_rootDir, "ExportRecover");
        var categoryDir = Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display");
        var finalDir = Path.Combine(categoryDir, "nv_dispwi.inf_amd64_1111");
        // Simulated crash: the old package was moved aside but the new one never reached its place.
        var replacedDir = finalDir + ".itshop_old";
        Directory.CreateDirectory(replacedDir);
        File.WriteAllText(Path.Combine(replacedDir, "nv_dispwi.inf"), "PREVIOUS_GOOD_PACKAGE");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir,
            ExistingBehavior = ExistingDestinationBehavior.SkipExisting
        });

        // The previous package is recovered first, looks complete (has an INF) and is therefore skipped untouched.
        Assert.Equal(OperationStatus.Skipped, result.Status);
        Assert.Equal("PREVIOUS_GOOD_PACKAGE", File.ReadAllText(Path.Combine(finalDir, "nv_dispwi.inf")));
        Assert.False(Directory.Exists(replacedDir));
    }

    // ---- Fix 3: manifest consistency ----
    private static DriverBackupManifest ReadManifest(string manifestPath) =>
        JsonSerializer.Deserialize<DriverBackupManifest>(
            File.ReadAllText(manifestPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    [Fact]
    public async Task ExtractDriversAsync_VerificationFailedPackage_IsNotListedInManifestOrLeftOnDisk()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("ManifestFailWin");
        var badDir = Path.Combine(winDir, "System32", "DriverStore", "FileRepository", "bad.inf_amd64_4444");
        Directory.CreateDirectory(badDir);
        File.WriteAllText(Path.Combine(badDir, "bad.inf"), "[Version]\nClass=Net\nCatalogFile=missing.cat", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(badDir, "bad.sys"), [1, 2, 3]);

        var badPkg = packages[1] with
        {
            Id = "bad-1",
            InfName = "bad.inf",
            OriginalInfName = "bad.inf",
            PublishedInfName = "oem9.inf",
            InfPath = Path.Combine(badDir, "bad.inf"),
            PackageLocation = badDir,
            CatalogFile = "missing.cat"
        };

        var destDir = Path.Combine(_rootDir, "ExportManifestFail");
        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0], badPkg],
            Mode = DriverExtractionMode.All,
            DestinationRoot = destDir
        });

        Assert.Equal(OperationStatus.PartialSuccess, result.Status);
        var manifest = ReadManifest(result.ManifestPath);
        Assert.Single(manifest.Packages);
        Assert.Equal("01 - Display", manifest.Packages[0].CategoryFolder);
        Assert.False(Directory.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "02 - Net", "bad.inf_amd64_4444")));
    }

    [Fact]
    public async Task ExtractDriversAsync_SamePackageWithDifferentSourceId_DoesNotDuplicateManifestEntry()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("StableIdWin");
        var destDir = Path.Combine(_rootDir, "ExportStableId");
        var service = CreateService();

        await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir
        });

        // Same package seen from another session (e.g. a different drive letter => different Id).
        var second = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0] with { Id = "d:\\windows\\other-session-id" }],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir,
            ExistingBehavior = ExistingDestinationBehavior.OverwriteExisting
        });

        Assert.Equal(OperationStatus.Success, second.Status);
        Assert.Single(ReadManifest(second.ManifestPath).Packages);
    }

    [Fact]
    public async Task ExtractDriversAsync_ManifestMerge_DropsEntriesWhosePackageFolderWasDeleted()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("PruneWin");
        var destDir = Path.Combine(_rootDir, "ExportPrune");
        var service = CreateService();

        await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0], packages[1]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir
        });

        Directory.Delete(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "02 - Net", "netwtw08.inf_amd64_2222"), recursive: true);

        var second = await service.ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir,
            ExistingBehavior = ExistingDestinationBehavior.OverwriteExisting
        });

        var manifest = ReadManifest(second.ManifestPath);
        Assert.Single(manifest.Packages);
        Assert.Equal("01 - Display", manifest.Packages[0].CategoryFolder);
    }

    [Fact]
    public async Task ExtractDriversAsync_UnreadableExistingManifest_IsBackedUpBeforeBeingReplaced()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("CorruptManifestWin");
        var destDir = Path.Combine(_rootDir, "ExportCorruptManifest");
        var infoDir = Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "Backup_Info");
        Directory.CreateDirectory(infoDir);
        File.WriteAllText(Path.Combine(infoDir, "Manifest.json"), "{ this is not valid json");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = destDir
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Single(Directory.EnumerateFiles(infoDir, "Manifest.json.corrupt-*.bak"));
        Assert.Single(ReadManifest(result.ManifestPath).Packages);
    }

    // ---- Fix 1: standalone INF packages ----
    private DriverPackageInfo CreateStandaloneInfPackage(string winDir, string infName, params string[] includedFiles)
    {
        var infDir = Path.Combine(winDir, "INF");
        Directory.CreateDirectory(infDir);
        var infPath = Path.Combine(infDir, infName);
        File.WriteAllText(infPath, "[Version]\nClass=Net", Encoding.UTF8);

        return new DriverPackageInfo
        {
            Id = $"standalone-{infName}",
            DriverName = "Standalone Driver",
            InfName = infName,
            OriginalInfName = infName,
            PublishedInfName = infName,
            Category = DriverPackageCategory.Network,
            InfPath = infPath,
            PackageSource = "Windows INF",
            PackageLocation = infDir,
            IncludedFiles = includedFiles,
            Status = DriverPackageStatus.Analyzed
        };
    }

    [Fact]
    public async Task ExtractDriversAsync_StandaloneInfWhereNothingReferencedIsFound_FailsInsteadOfBackingUpInfOnly()
    {
        var (winDir, _) = CreateSampleWindowsWithDrivers("StandaloneNoneWin");
        var pkg = CreateStandaloneInfPackage(winDir, "oem77.inf", "oem77.inf", "ghost.sys", "ghost2.dll");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [pkg],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = Path.Combine(_rootDir, "ExportStandaloneNone")
        });

        Assert.Equal(OperationStatus.Failed, result.Status);
        Assert.Contains("none of", result.PackageResults[0].Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExtractDriversAsync_StandaloneInfWithSomeMissingFiles_SucceedsButReportsMissingFiles()
    {
        var (winDir, _) = CreateSampleWindowsWithDrivers("StandalonePartialWin");
        File.WriteAllBytes(Path.Combine(winDir, "System32", "drivers", "real.sys"), [1, 2, 3]);
        var pkg = CreateStandaloneInfPackage(winDir, "oem78.inf", "oem78.inf", "real.sys", "ghost.sys");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [pkg],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = Path.Combine(_rootDir, "ExportStandalonePartial")
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        var pkgResult = Assert.Single(result.PackageResults);
        Assert.Equal("ghost.sys", Assert.Single(pkgResult.MissingFiles));
        Assert.Contains(result.Warnings, w => w.Contains("not found", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Fix 8: collision suffix is a stable identity hash, not an order-dependent counter ----
    [Fact]
    public async Task ExtractDriversAsync_FolderNameCollision_UsesIdentityHashSuffixInsteadOfCounter()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("CollisionWin");
        var twinDir = Path.Combine(_rootDir, "OtherStore", "nv_dispwi.inf_amd64_1111");
        Directory.CreateDirectory(twinDir);
        File.WriteAllText(Path.Combine(twinDir, "nv_dispwi.inf"), "[Version]\nClass=Display", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(twinDir, "twin.sys"), [9, 9]);

        // A different source package that maps to the same destination folder name as packages[0].
        var twin = packages[0] with
        {
            Id = "disp-twin",
            InfPath = Path.Combine(twinDir, "nv_dispwi.inf"),
            PackageLocation = twinDir,
            CatalogFile = string.Empty
        };

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0], twin],
            Mode = DriverExtractionMode.All,
            DestinationRoot = Path.Combine(_rootDir, "ExportCollision")
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        var folders = result.PackageResults.Select(r => Path.GetFileName(r.DestinationPath)).ToArray();
        Assert.Equal(2, folders.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("nv_dispwi.inf_amd64_1111", folders);
        Assert.Matches(@"^nv_dispwi\.inf_amd64_1111_oem1_[0-9a-f]{8}$", folders.Single(f => f != "nv_dispwi.inf_amd64_1111"));
    }

    // ---- Incremental manifest ----
    private sealed class RecordingManifestWriter(int failFromCall = int.MaxValue) : IBackupManifestWriter
    {
        private readonly JsonBackupManifestWriter _inner = new();
        public List<int> PackageCountsPerWrite { get; } = [];

        public async Task<string> WriteManifestAsync(
            string backupRootDirectory,
            DriverBackupManifest manifest,
            CancellationToken cancellationToken = default)
        {
            var call = PackageCountsPerWrite.Count + 1;
            PackageCountsPerWrite.Add(manifest.Packages.Count);
            if (call >= failFromCall)
            {
                throw new IOException("Simulated manifest write failure");
            }

            return await _inner.WriteManifestAsync(backupRootDirectory, manifest, cancellationToken);
        }
    }

    private static DriverExtractionService CreateServiceWithWriter(IBackupManifestWriter writer) =>
        new(
            new RecordingOnlinePackageResolver(),
            new DriverPackageVerifier(),
            new StubDiskSpaceProvider(),
            new StubMachineModelResolver(),
            writer,
            new NullAppLogger());

    [Fact]
    public async Task ExtractDriversAsync_WritesManifestAfterFirstPackageNotOnlyAtTheEnd()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("CheckpointWin");
        var writer = new RecordingManifestWriter();

        var result = await CreateServiceWithWriter(writer).ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = packages,
            Mode = DriverExtractionMode.All,
            DestinationRoot = Path.Combine(_rootDir, "ExportCheckpoint")
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        // Checkpoint right after the first successful package, then the final write with everything.
        Assert.Equal(2, writer.PackageCountsPerWrite.Count);
        Assert.Equal(1, writer.PackageCountsPerWrite[0]);
        Assert.Equal(3, writer.PackageCountsPerWrite[1]);
        Assert.Equal(3, ReadManifest(result.ManifestPath).Packages.Count);
    }

    [Fact]
    public async Task ExtractDriversAsync_FinalManifestWriteFails_KeepsEarlierCheckpointAndWarns()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("CheckpointFailWin");
        var writer = new RecordingManifestWriter(failFromCall: 2);

        var result = await CreateServiceWithWriter(writer).ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = packages,
            Mode = DriverExtractionMode.All,
            DestinationRoot = Path.Combine(_rootDir, "ExportCheckpointFail")
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.True(File.Exists(result.ManifestPath));
        Assert.Single(ReadManifest(result.ManifestPath).Packages); // the checkpoint written after package #1
        Assert.Contains(result.Warnings, w => w.Contains("Manifest.json", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Latest version only ----
    private DriverPackageInfo CreateVersionedDisplayPackage(
        string winDir, DriverPackageInfo template, string hashSuffix, string date, string version)
    {
        var dir = Path.Combine(winDir, "System32", "DriverStore", "FileRepository", $"nv_dispwi.inf_amd64_{hashSuffix}");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "nv_dispwi.inf"), "[Version]\nClass=Display\nCatalogFile=nv.cat", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(dir, "nv.cat"), [1, 2, 3, 4]);
        File.WriteAllBytes(Path.Combine(dir, "nvlddmkm.sys"), [10, 20, 30]);

        return template with
        {
            Id = $"disp-{hashSuffix}",
            InfPath = Path.Combine(dir, "nv_dispwi.inf"),
            PackageLocation = dir,
            Date = date,
            Version = version
        };
    }

    [Fact]
    public async Task ExtractDriversAsync_KeepLatestVersionOnly_SkipsStrictlyOlderVersionsAndReportsThem()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("LatestOnlyWin");
        var older = CreateVersionedDisplayPackage(winDir, packages[0], "aaaa", "2023-01-01", "31.0.15.1000");
        var newer = CreateVersionedDisplayPackage(winDir, packages[0], "bbbb", "2024-06-01", "32.0.15.2000");
        var destDir = Path.Combine(_rootDir, "ExportLatestOnly");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [older, newer, packages[1]],
            Mode = DriverExtractionMode.All,
            DestinationRoot = destDir,
            KeepLatestVersionOnly = true
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(2, result.SucceededCount);
        var displayDir = Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display");
        Assert.True(Directory.Exists(Path.Combine(displayDir, "nv_dispwi.inf_amd64_bbbb")));
        Assert.False(Directory.Exists(Path.Combine(displayDir, "nv_dispwi.inf_amd64_aaaa")));
        Assert.Contains(result.Warnings, w => w.Contains("older driver version", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExtractDriversAsync_KeepLatestVersionOnly_IsIgnoredForExplicitlySelectedPackages()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("LatestSelectedWin");
        var older = CreateVersionedDisplayPackage(winDir, packages[0], "aaaa", "2023-01-01", "31.0.15.1000");
        var newer = CreateVersionedDisplayPackage(winDir, packages[0], "bbbb", "2024-06-01", "32.0.15.2000");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [older, newer],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = Path.Combine(_rootDir, "ExportLatestSelected"),
            KeepLatestVersionOnly = true
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(2, result.SucceededCount);
    }

    [Fact]
    public async Task ExtractDriversAsync_KeepLatestVersionOnly_KeepsEqualAndIncomparableVersions()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("LatestAmbiguousWin");
        // Same date+version twice (e.g. the same driver staged under two hashes): not strictly older => both kept.
        var equalA = CreateVersionedDisplayPackage(winDir, packages[0], "aaaa", "2024-06-01", "32.0.15.2000");
        var equalB = CreateVersionedDisplayPackage(winDir, packages[0], "bbbb", "2024-06-01", "32.0.15.2000");
        // Nothing comparable (placeholder metadata): never guess.
        var unknownA = CreateVersionedDisplayPackage(winDir, packages[0] with { OriginalInfName = "other.inf" }, "cccc", "Unavailable", "Unavailable");
        var unknownB = CreateVersionedDisplayPackage(winDir, packages[0] with { OriginalInfName = "other.inf" }, "dddd", "Unavailable", "Unavailable");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [equalA, equalB, unknownA, unknownB],
            Mode = DriverExtractionMode.All,
            DestinationRoot = Path.Combine(_rootDir, "ExportLatestAmbiguous"),
            KeepLatestVersionOnly = true
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(4, result.SucceededCount);
        Assert.DoesNotContain(result.Warnings, w => w.Contains("older driver version", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExtractDriversAsync_KeepLatestVersionOnly_NeverDropsOlderPackageBoundToInstalledDevice()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("LatestInUseWin");
        var olderInUse = CreateVersionedDisplayPackage(winDir, packages[0], "aaaa", "2023-01-01", "31.0.15.1000") with { IsInUse = true };
        var newer = CreateVersionedDisplayPackage(winDir, packages[0], "bbbb", "2024-06-01", "32.0.15.2000") with { IsInUse = false };
        var destDir = Path.Combine(_rootDir, "ExportLatestInUse");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [olderInUse, newer],
            Mode = DriverExtractionMode.All,
            DestinationRoot = destDir,
            KeepLatestVersionOnly = true
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(2, result.SucceededCount);
        var displayDir = Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display");
        Assert.True(Directory.Exists(Path.Combine(displayDir, "nv_dispwi.inf_amd64_aaaa")));
        Assert.True(Directory.Exists(Path.Combine(displayDir, "nv_dispwi.inf_amd64_bbbb")));
        Assert.DoesNotContain(result.Warnings, w => w.Contains("older driver version", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExtractDriversAsync_KeepLatestVersionOnly_UnverifiedUsageWarnsOnlyWhenUsageIsUnknown()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("LatestUnknownUsageWin");
        var olderUnknown = CreateVersionedDisplayPackage(winDir, packages[0], "aaaa", "2023-01-01", "31.0.15.1000"); // IsInUse null
        var olderChecked = CreateVersionedDisplayPackage(winDir, packages[0], "cccc", "2022-01-01", "30.0.15.1000") with { IsInUse = false };
        var newer = CreateVersionedDisplayPackage(winDir, packages[0], "bbbb", "2024-06-01", "32.0.15.2000");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [olderUnknown, olderChecked, newer],
            Mode = DriverExtractionMode.All,
            DestinationRoot = Path.Combine(_rootDir, "ExportLatestUnknownUsage"),
            KeepLatestVersionOnly = true
        });

        Assert.Equal(1, result.SucceededCount);
        Assert.Contains(result.Warnings, w => w.StartsWith("2 older driver version", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Warnings, w => w.StartsWith("1 skipped older version", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Progress, long paths, unknown free space ----
    private sealed class SyncProgress<T> : IProgress<T>
    {
        public List<T> Items { get; } = [];
        public void Report(T value) => Items.Add(value);
    }

    private sealed class UnknownDiskSpaceProvider : IDiskSpaceProvider
    {
        public bool TryGetAvailableFreeSpace(string path, out long availableBytes)
        {
            availableBytes = 0;
            return false;
        }
    }

    [Fact]
    public async Task ExtractDriversAsync_ReportsFileLevelProgressInsideAPackage()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("ProgressWin");
        var progress = new SyncProgress<DriverExtractionProgress>();

        var result = await CreateService().ExtractDriversAsync(
            new DriverExtractionRequest
            {
                TargetWindows = BuildTarget(winDir, isOnline: true),
                Packages = [packages[0]],
                Mode = DriverExtractionMode.Selected,
                DestinationRoot = Path.Combine(_rootDir, "ExportProgress")
            },
            progress);

        Assert.Equal(OperationStatus.Success, result.Status);
        // One package only: anything strictly between 0 and 100 can only come from file/byte-level reporting.
        var inside = progress.Items.Where(p => p.Percentage > 0 && p.Percentage < 100).ToList();
        Assert.NotEmpty(inside);
        Assert.True(inside.All(p => p.Message.Contains("files", StringComparison.OrdinalIgnoreCase) ||
                                    p.Message.Contains("verifying", StringComparison.OrdinalIgnoreCase) ||
                                    p.Message.Contains("/", StringComparison.Ordinal)));

        var percentages = progress.Items.Select(p => p.Percentage).ToList();
        for (var i = 1; i < percentages.Count; i++)
        {
            Assert.True(percentages[i] >= percentages[i - 1], $"Progress went backwards at {i}: {percentages[i - 1]} -> {percentages[i]}");
        }

        Assert.Equal(100.0, percentages[^1]);
    }

    [Fact]
    public async Task ExtractDriversAsync_DestinationPathsOver259Characters_AreReportedAsWarning()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("LongPathWin");
        var pkgDir = Path.Combine(winDir, "System32", "DriverStore", "FileRepository", "longpath.inf_amd64_5555");
        var deepDir = Path.Combine(pkgDir, new string('d', 120));
        Directory.CreateDirectory(deepDir);
        File.WriteAllText(Path.Combine(pkgDir, "longpath.inf"), "[Version]\nClass=Net", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(deepDir, new string('f', 130) + ".sys"), [1, 2, 3]);

        var pkg = packages[1] with
        {
            Id = "long-1",
            InfName = "longpath.inf",
            OriginalInfName = "longpath.inf",
            PublishedInfName = "oem55.inf",
            InfPath = Path.Combine(pkgDir, "longpath.inf"),
            PackageLocation = pkgDir,
            CatalogFile = string.Empty
        };

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [pkg],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = Path.Combine(_rootDir, "ExportLongPath")
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        var pkgResult = Assert.Single(result.PackageResults);
        Assert.Equal(1, pkgResult.LongPathCount);
        Assert.True(pkgResult.MaxDestinationPathLength > 259);
        Assert.Contains(result.Warnings, w => w.Contains("259", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExtractDriversAsync_ShortPaths_ProduceNoLongPathWarning()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("ShortPathWin");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = Path.Combine(_rootDir, "ExportShortPath")
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(0, result.PackageResults[0].LongPathCount);
        Assert.DoesNotContain(result.Warnings, w => w.Contains("259", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExtractDriversAsync_UnknownFreeSpace_StillExtractsAndWarnsThatCheckWasSkipped()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("UnknownSpaceWin");

        var result = await CreateService(diskSpace: new UnknownDiskSpaceProvider()).ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0]],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = Path.Combine(_rootDir, "ExportUnknownSpace")
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Contains(result.Warnings, w => w.Contains("could not be determined", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Active drivers only ----
    [Fact]
    public async Task ExtractDriversAsync_ActiveDriversOnly_KeepsBoundAndUnknownSkipsUnbound()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("ActiveOnlyWin");
        var destDir = Path.Combine(_rootDir, "ExportActiveOnly");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages =
            [
                packages[0] with { IsInUse = true },
                packages[1] with { IsInUse = false },
                packages[2] // IsInUse null: usage unknown => kept
            ],
            Mode = DriverExtractionMode.All,
            DestinationRoot = destDir,
            ActiveDriversOnly = true
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(2, result.SucceededCount);
        Assert.False(Directory.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "02 - Net", "netwtw08.inf_amd64_2222")));
        Assert.Contains(result.Warnings, w => w.StartsWith("1 driver package(s) not bound", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Warnings, w => w.Contains("could not be determined for 1 package", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExtractDriversAsync_ActiveDriversOnly_IsIgnoredForExplicitlySelectedPackages()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("ActiveSelectedWin");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [packages[0] with { IsInUse = false }, packages[1] with { IsInUse = false }],
            Mode = DriverExtractionMode.Selected,
            DestinationRoot = Path.Combine(_rootDir, "ExportActiveSelected"),
            ActiveDriversOnly = true
        });

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(2, result.SucceededCount);
    }

    [Fact]
    public async Task ExtractDriversAsync_ActiveDriversOnly_CombinesWithLatestVersionOnly()
    {
        var (winDir, packages) = CreateSampleWindowsWithDrivers("ActiveLatestWin");
        var olderBound = CreateVersionedDisplayPackage(winDir, packages[0], "aaaa", "2023-01-01", "31.0.15.1000") with { IsInUse = true };
        var newerUnbound = CreateVersionedDisplayPackage(winDir, packages[0], "bbbb", "2024-06-01", "32.0.15.2000") with { IsInUse = false };
        var destDir = Path.Combine(_rootDir, "ExportActiveLatest");

        var result = await CreateService().ExtractDriversAsync(new DriverExtractionRequest
        {
            TargetWindows = BuildTarget(winDir, isOnline: true),
            Packages = [olderBound, newerUnbound],
            Mode = DriverExtractionMode.All,
            DestinationRoot = destDir,
            ActiveDriversOnly = true,
            KeepLatestVersionOnly = true
        });

        // Only the bound (older) one survives the active filter, so "latest only" has nothing to trim.
        Assert.Equal(1, result.SucceededCount);
        Assert.True(Directory.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display", "nv_dispwi.inf_amd64_aaaa")));
        Assert.False(Directory.Exists(Path.Combine(destDir, "ASUS_ROG_STRIX_G15", "01 - Display", "nv_dispwi.inf_amd64_bbbb")));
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
