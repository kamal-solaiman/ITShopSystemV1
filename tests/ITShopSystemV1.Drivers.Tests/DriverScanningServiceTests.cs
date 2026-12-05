using System.IO;
using System.Text;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure.Drivers;
using ITShopSystemV1.Infrastructure.Windows;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class DriverScanningServiceTests : IDisposable
{
    private readonly string _rootDir;

    public DriverScanningServiceTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), $"itshop-driverscan-tests-{Guid.NewGuid():N}");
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

    private sealed class RecordingOnlineEnumerator(IReadOnlyDictionary<string, string>? mappings = null) : IOnlineDriverEnumerator
    {
        public int CallCount { get; private set; }

        public IReadOnlyDictionary<string, string> GetPublishedInfToDriverStorePaths(
            string windowsDirectory,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return mappings ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private sealed class StubOfflineRegistryReader(OfflineDriverDatabaseResult? dbResult = null) : IOfflineRegistryReader
    {
        public int SystemHiveCallCount { get; private set; }

        public OfflineWindowsRegistryMetadata ReadSoftwareCurrentVersion(
            string softwareHivePath,
            CancellationToken cancellationToken = default) => new() { HiveParsed = false };

        public OfflineDriverDatabaseResult ReadSystemDriverInfMappings(
            string systemHivePath,
            CancellationToken cancellationToken = default)
        {
            SystemHiveCallCount++;
            return dbResult ?? new OfflineDriverDatabaseResult
            {
                HiveParsed = false,
                ErrorMessage = "No SYSTEM hive in test layout"
            };
        }

        public OfflineMachineIdentityResult ReadSystemMachineIdentity(
            string systemHivePath,
            CancellationToken cancellationToken = default) => new() { HiveParsed = false };
    }

    private sealed class StubSignatureInspector : IDriverSignatureInspector
    {
        public bool? LastIsOnlineTarget { get; private set; }

        public string InspectSignature(
            string packageDirectory,
            string catalogFileName,
            IReadOnlyList<string> packageFiles,
            bool isOnlineTarget)
        {
            LastIsOnlineTarget = isOnlineTarget;
            if (string.IsNullOrWhiteSpace(catalogFileName))
            {
                return "No Catalog Specified";
            }

            return isOnlineTarget
                ? $"Verified ({catalogFileName})"
                : $"Signed Offline ({catalogFileName})";
        }
    }

    private sealed class StubPeMetadataReader : IPeMetadataReader
    {
        public PeBinaryMetadata ReadMetadata(string filePath) => new()
        {
            Architecture = "x64",
            IsValidPe = true
        };
    }

    private static DriverScanningService CreateService(
        IOnlineDriverEnumerator? onlineEnumerator = null,
        IOfflineRegistryReader? offlineReader = null,
        IDriverSignatureInspector? signatureInspector = null)
    {
        return new DriverScanningService(
            new WindowsInfParser(),
            new DriverClassificationService(),
            signatureInspector ?? new StubSignatureInspector(),
            onlineEnumerator ?? new RecordingOnlineEnumerator(),
            offlineReader ?? new StubOfflineRegistryReader(),
            new StubPeMetadataReader(),
            new NullAppLogger());
    }

    private static WindowsInstallation BuildTarget(string windowsDir, bool isCurrent, bool isManual = false, bool isUsable = true) => new()
    {
        Id = isCurrent ? "current" : "offline",
        IsCurrentWindows = isCurrent,
        IsManualSelection = isManual,
        Confidence = isUsable ? WindowsDetectionConfidence.ValidInstallation : WindowsDetectionConfidence.InvalidOrInaccessible,
        ConfidenceReason = isUsable ? "Valid Windows layout." : "Target directory does not exist.",
        SystemInfo = new WindowsSystemInformation
        {
            ProductName = "Windows 11 Pro",
            WindowsDirectory = windowsDir,
            SystemDirectory = Path.Combine(windowsDir, "System32"),
            InstallationPath = windowsDir
        }
    };

    private string CreateWindowsLayout(string name)
    {
        var winDir = Path.Combine(_rootDir, name);
        Directory.CreateDirectory(Path.Combine(winDir, "System32", "DriverStore", "FileRepository"));
        Directory.CreateDirectory(Path.Combine(winDir, "System32", "Config"));
        Directory.CreateDirectory(Path.Combine(winDir, "INF"));
        return winDir;
    }

    private static string WritePackage(
        string windowsDir,
        string packageFolderName,
        string infFileName,
        string infContent,
        string? catalogFileName = null,
        string? sysFileName = null)
    {
        var pkgDir = Path.Combine(windowsDir, "System32", "DriverStore", "FileRepository", packageFolderName);
        Directory.CreateDirectory(pkgDir);

        var infPath = Path.Combine(pkgDir, infFileName);
        File.WriteAllText(infPath, infContent, Encoding.UTF8);

        if (!string.IsNullOrWhiteSpace(catalogFileName))
        {
            File.WriteAllBytes(Path.Combine(pkgDir, catalogFileName), [1, 2, 3, 4]);
        }

        if (!string.IsNullOrWhiteSpace(sysFileName))
        {
            File.WriteAllBytes(Path.Combine(pkgDir, sysFileName), new byte[1024]);
        }

        return infPath;
    }

    // Scenario 1: Valid Current Windows target
    [Fact]
    public async Task ScanDriversAsync_OnlineTarget_UsesOnlineEnumerator_AndExtractsCompleteMetadata()
    {
        var winDir = CreateWindowsLayout("OnlineWin");
        var infPath = WritePackage(
            winDir,
            "nv_dispwi.inf_amd64_abcd1234",
            "nv_dispwi.inf",
            """
            [Version]
            Class=Display
            ClassGuid={4d36e968-e325-11ce-bfc1-08002be10318}
            Provider=%NV%
            DriverVer=08/14/2024,32.0.15.6094
            CatalogFile=nv_disp.cat
            [Manufacturer]
            %NV%=Models,NTamd64
            [Models.NTamd64]
            %RTX%=Inst, PCI\VEN_10DE&DEV_2684
            [Strings]
            NV="NVIDIA"
            RTX="NVIDIA GeForce RTX 4090"
            """,
            catalogFileName: "nv_disp.cat",
            sysFileName: "nvlddmkm.sys");

        File.Copy(infPath, Path.Combine(winDir, "INF", "oem14.inf"));

        var onlineEnum = new RecordingOnlineEnumerator(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["oem14.inf"] = infPath
        });
        var sigInspector = new StubSignatureInspector();
        var service = CreateService(onlineEnumerator: onlineEnum, signatureInspector: sigInspector);

        var result = await service.ScanDriversAsync(BuildTarget(winDir, isCurrent: true));

        Assert.False(result.TargetInvalid);
        Assert.True(result.IsOnlineTarget);
        Assert.Equal(1, onlineEnum.CallCount);
        Assert.True(sigInspector.LastIsOnlineTarget);

        var pkg = Assert.Single(result.Packages);
        Assert.Equal("NVIDIA GeForce RTX 4090", pkg.DriverName);
        Assert.Equal("oem14.inf", pkg.InfName);
        Assert.Equal("nv_dispwi.inf", pkg.OriginalInfName);
        Assert.Equal("oem14.inf", pkg.PublishedInfName);
        Assert.Equal("NVIDIA", pkg.ProviderName);
        Assert.Equal("32.0.15.6094", pkg.Version);
        Assert.Equal("08/14/2024", pkg.Date);
        Assert.Equal(DriverPackageCategory.Display, pkg.Category);
        Assert.Equal("x64", pkg.Architecture);
        Assert.Equal("DriverStore", pkg.PackageSource);
        Assert.Equal(DriverPackageStatus.Extractable, pkg.Status);
        Assert.Contains(@"PCI\VEN_10DE&DEV_2684", pkg.HardwareIds);
    }

    // Scenario 2: Valid Offline Windows target (strictly isolated from host OS)
    [Fact]
    public async Task ScanDriversAsync_OfflineTarget_NeverCallsOnlineEnumerator_AndReportsLimitations()
    {
        var winDir = CreateWindowsLayout("OfflineWin");
        WritePackage(
            winDir,
            "netwtw08.inf_amd64_beef0001",
            "netwtw08.inf",
            """
            [Version]
            Class=Net
            ClassGuid={4d36e972-e325-11ce-bfc1-08002be10318}
            Provider=%Intel%
            DriverVer=05/01/2024,23.50.0.6
            CatalogFile=netwtw08.cat
            [Manufacturer]
            %Intel%=Models,NTamd64
            [Models.NTamd64]
            %WiFi%=Inst, PCI\VEN_8086&DEV_51F1
            [Strings]
            Intel="Intel Corporation"
            WiFi="Intel(R) Wi-Fi 6E AX211"
            """,
            catalogFileName: "netwtw08.cat");

        var onlineEnum = new RecordingOnlineEnumerator();
        var offlineReg = new StubOfflineRegistryReader(new OfflineDriverDatabaseResult
        {
            HiveParsed = true,
            PublishedInfToPackageFolder = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["oem22.inf"] = "netwtw08.inf_amd64_beef0001"
            }
        });
        var sigInspector = new StubSignatureInspector();
        var service = CreateService(onlineEnum, offlineReg, sigInspector);

        var result = await service.ScanDriversAsync(BuildTarget(winDir, isCurrent: false));

        Assert.False(result.IsOnlineTarget);
        Assert.Equal(0, onlineEnum.CallCount);
        Assert.Equal(1, offlineReg.SystemHiveCallCount);
        Assert.False(sigInspector.LastIsOnlineTarget);
        Assert.NotEmpty(result.Limitations);

        var pkg = Assert.Single(result.Packages);
        Assert.Equal("oem22.inf", pkg.InfName);
        Assert.Equal("netwtw08.inf", pkg.OriginalInfName);
        Assert.Equal(DriverPackageCategory.Network, pkg.Category);
    }

    // Scenario 3: Manually selected Windows directory
    [Fact]
    public async Task ScanDriversAsync_ManualFolderTarget_ScansWithoutHostContamination()
    {
        var winDir = CreateWindowsLayout("ManualWin");
        var infContent = """
            [Version]
            Class=MEDIA
            ClassGuid={4d36e96c-e325-11ce-bfc1-08002be10318}
            Provider="Realtek"
            DriverVer=02/10/2024,6.0.9610.1
            [Manufacturer]
            "Realtek"=Models,NTamd64
            [Models.NTamd64]
            "Realtek Audio Universal"=Inst, HDAUDIO\FUNC_01&VEN_10EC
            """;

        WritePackage(winDir, "hdxrt.inf_amd64_9999", "hdxrt.inf", infContent);
        // Also place a standalone oem99.inf with no DriverStore folder
        File.WriteAllText(Path.Combine(winDir, "INF", "oem99.inf"), infContent.Replace("Realtek Audio Universal", "Orphaned OEM Audio"));

        var onlineEnum = new RecordingOnlineEnumerator();
        var service = CreateService(onlineEnumerator: onlineEnum);

        var result = await service.ScanDriversAsync(BuildTarget(winDir, isCurrent: false, isManual: true));

        Assert.Equal(0, onlineEnum.CallCount);
        Assert.Equal(2, result.Packages.Count);
        Assert.Contains(result.Packages, p => p.PackageSource == "DriverStore");
        Assert.Contains(result.Packages, p => p.PackageSource == "Windows INF" && p.InfName == "oem99.inf");
    }

    // Scenario 4: Missing or invalid target directory
    [Fact]
    public async Task ScanDriversAsync_InvalidOrMissingTarget_ReturnsTargetInvalidAndNoMockData()
    {
        var missingPath = Path.Combine(_rootDir, "DoesNotExist", "Windows");
        var service = CreateService();

        var result = await service.ScanDriversAsync(BuildTarget(missingPath, isCurrent: false, isUsable: false));

        Assert.True(result.TargetInvalid);
        Assert.Empty(result.Packages);
        Assert.False(string.IsNullOrWhiteSpace(result.SummaryMessage));
    }

    // Scenario 5: Duplicate INF / DriverStore correlation merged without duplicate package rows
    [Fact]
    public async Task ScanDriversAsync_DuplicateOemAndDriverStoreCorrelation_ProducesSinglePackageEntry()
    {
        var winDir = CreateWindowsLayout("DupWin");
        var infContent = """
            [Version]
            Class=Bluetooth
            ClassGuid={e0cbf06c-cd8b-4647-bb8a-263b43f0f974}
            Provider="Intel"
            DriverVer=03/12/2024,23.30.0.3
            CatalogFile=ibtusb.cat
            [Manufacturer]
            "Intel"=Models,NTamd64
            [Models.NTamd64]
            "Intel Wireless Bluetooth"=Inst, USB\VID_8087&PID_0033
            """;

        WritePackage(winDir, "ibtusb.inf_amd64_1111", "ibtusb.inf", infContent, catalogFileName: "ibtusb.cat");
        File.WriteAllText(Path.Combine(winDir, "INF", "oem7.inf"), infContent);

        // Even when offline SYSTEM hive fails, header signature correlation matches oem7.inf to DriverStore!
        var service = CreateService();
        var result = await service.ScanDriversAsync(BuildTarget(winDir, isCurrent: false));

        var pkg = Assert.Single(result.Packages);
        Assert.Equal("oem7.inf", pkg.InfName);
        Assert.Equal("ibtusb.inf", pkg.OriginalInfName);
        Assert.Equal("DriverStore", pkg.PackageSource);
    }

    // Scenario 6: Missing/incomplete INF metadata handled gracefully without fabricated data
    [Fact]
    public async Task ScanDriversAsync_IncompleteInfMetadata_UsesUnavailableMarkersGracefully()
    {
        var winDir = CreateWindowsLayout("IncompleteWin");
        WritePackage(
            winDir,
            "legacy_pkg_001",
            "minimal.inf",
            """
            [Version]
            Signature="$WINDOWS NT$"
            """);

        var service = CreateService();
        var result = await service.ScanDriversAsync(BuildTarget(winDir, isCurrent: false));

        var pkg = Assert.Single(result.Packages);
        Assert.Equal("minimal.inf", pkg.DriverName);
        Assert.Equal("Unavailable", pkg.ProviderName);
        Assert.Equal("Unavailable", pkg.Version);
        Assert.Equal("Unavailable", pkg.Date);
        Assert.Equal(DriverPackageCategory.Other, pkg.Category);
    }

    // Scenario 7: Classification across multiple hardware categories
    [Fact]
    public async Task ScanDriversAsync_MultiCategoryPackages_ClassifiesAccurately()
    {
        var winDir = CreateWindowsLayout("ClassifyWin");
        WritePackage(winDir, "disp.inf_amd64_1", "disp.inf", "[Version]\nClass=Display\nProvider=AMD\nDriverVer=01/01/2024,1.0.0.0\n[Manufacturer]\n\"AMD\"=M\n[M]\n\"AMD Radeon\"=I,PCI\\VEN_1002");
        WritePackage(winDir, "stor.inf_amd64_1", "stor.inf", "[Version]\nClass=SCSIAdapter\nProvider=Samsung\nDriverVer=01/01/2024,1.0.0.0\n[Manufacturer]\n\"Samsung\"=M\n[M]\n\"Samsung NVMe\"=I,PCI\\VEN_144D");
        WritePackage(winDir, "chip.inf_amd64_1", "chip.inf", "[Version]\nClass=System\nProvider=Intel\nDriverVer=01/01/2024,1.0.0.0\n[Manufacturer]\n\"Intel\"=M\n[M]\n\"Intel(R) SMBus Controller\"=I,PCI\\VEN_8086");

        var service = CreateService();
        var result = await service.ScanDriversAsync(BuildTarget(winDir, isCurrent: false));

        Assert.Equal(3, result.Packages.Count);
        Assert.Contains(result.Packages, p => p.Category == DriverPackageCategory.Display);
        Assert.Contains(result.Packages, p => p.Category == DriverPackageCategory.Storage);
        Assert.Contains(result.Packages, p => p.Category == DriverPackageCategory.Chipset);
    }

    // Scenario 8: Large driver collection handling with progress reporting
    [Fact]
    public async Task ScanDriversAsync_LargeCollection_CompletesWithProgressAndDeterminism()
    {
        var winDir = CreateWindowsLayout("LargeWin");
        for (var i = 0; i < 150; i++)
        {
            WritePackage(
                winDir,
                $"drv{i:D3}.inf_amd64_0001",
                $"drv{i:D3}.inf",
                $"[Version]\nClass=System\nProvider=Contoso\nDriverVer=01/01/2024,1.0.{i}.0\n[Manufacturer]\n\"Contoso\"=M\n[M]\n\"Contoso Device {i:D3}\"=I,PCI\\VEN_9999&DEV_{i:D4}");
        }

        var progressReports = new List<DriverScanProgress>();
        var progress = new Progress<DriverScanProgress>(p => progressReports.Add(p));
        var service = CreateService();

        var result = await service.ScanDriversAsync(BuildTarget(winDir, isCurrent: false), progress);

        Assert.False(result.WasCancelled);
        Assert.Equal(150, result.Packages.Count);
        Assert.NotEmpty(progressReports);
    }

    // Scenario 9: Cancellation during scanning
    [Fact]
    public async Task ScanDriversAsync_WhenCancelled_StopsCleanlyAndSetsWasCancelled()
    {
        var winDir = CreateWindowsLayout("CancelWin");
        for (var i = 0; i < 40; i++)
        {
            WritePackage(
                winDir,
                $"pkg{i:D2}.inf_amd64_0001",
                $"pkg{i:D2}.inf",
                "[Version]\nClass=System\nProvider=Contoso\nDriverVer=01/01/2024,1.0.0.0");
        }

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var service = CreateService();
        var result = await service.ScanDriversAsync(BuildTarget(winDir, isCurrent: false), cancellationToken: cts.Token);

        Assert.True(result.WasCancelled);
    }

    [Fact]
    public async Task ScanDriversAsync_PartialOfflineSystemHive_CorrelatesRemainingOemInfsByHeaderWithoutDuplication()
    {
        var winDir = CreateWindowsLayout("PartialHiveWin");
        WritePackage(
            winDir,
            "netwtw08.inf_amd64_beef0001",
            "netwtw08.inf",
            """
            [Version]
            Class=Net
            ClassGuid={4d36e972-e325-11ce-bfc1-08002be10318}
            Provider="Intel"
            DriverVer=05/01/2024,23.50.0.6
            CatalogFile=netwtw08.cat
            """);

        var secondInfContent = """
            [Version]
            Class=Display
            ClassGuid={4d36e968-e325-11ce-bfc1-08002be10318}
            Provider="NVIDIA"
            DriverVer=08/14/2024,32.0.15.6094
            CatalogFile=nv_disp.cat
            """;

        WritePackage(winDir, "nv_dispwi.inf_amd64_abcd1234", "nv_dispwi.inf", secondInfContent);
        File.WriteAllText(Path.Combine(winDir, "INF", "oem23.inf"), secondInfContent);

        var offlineReg = new StubOfflineRegistryReader(new OfflineDriverDatabaseResult
        {
            HiveParsed = true,
            PublishedInfToPackageFolder = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["oem22.inf"] = "netwtw08.inf_amd64_beef0001"
            }
        });

        var service = CreateService(offlineReader: offlineReg);
        var result = await service.ScanDriversAsync(BuildTarget(winDir, isCurrent: false));

        Assert.Equal(2, result.Packages.Count);
        Assert.Contains(result.Packages, p => p.InfName == "oem22.inf" && p.PackageSource == "DriverStore");
        Assert.Contains(result.Packages, p => p.InfName == "oem23.inf" && p.OriginalInfName == "nv_dispwi.inf" && p.PackageSource == "DriverStore");
    }
}
