using System.IO;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Modules.Drivers.Interfaces;
using ITShopSystemV1.Modules.Drivers.Models;
using ITShopSystemV1.Modules.Drivers.ViewModels;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

/// <summary>
/// ViewModel unit and Phase 3 UI-integration tests for DriversWorkspaceViewModel.
/// </summary>
public sealed class DriversWorkspaceViewModelTests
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

    private sealed class StubEnvironmentInfoService : IEnvironmentInfoService
    {
        public EnvironmentInfo GetCurrentEnvironment() => new()
        {
            Mode = RuntimeEnvironmentMode.StandardWindows,
            OperatingSystemDescription = "Microsoft Windows 11 Pro",
            Architecture = "X64",
            IsElevated = true,
            DotNetVersion = ".NET 10.0.0",
            ApplicationVersion = "1.0.0",
            LogDirectory = Path.GetTempPath(),
            MachineName = "TEST-WORKSTATION"
        };
    }

    private sealed class StubStorageDiscoveryService(StorageDiscoveryResult result) : IStorageDiscoveryService
    {
        public Task<StorageDiscoveryResult> DiscoverStorageAsync(
            IProgress<WindowsDetectionProgress>? progress = null,
            CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private sealed class StubWindowsDetectionService : IWindowsDetectionService
    {
        public WindowsDetectionResult AllResult { get; set; } = new();
        public Func<IEnumerable<StoragePartition>, IReadOnlyList<WindowsInstallation>>? OfflineByPartition { get; set; }
        public Func<string, WindowsInstallation>? ManualValidator { get; set; }

        public Task<WindowsInstallation?> DetectCurrentWindowsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(AllResult.CurrentInstallation);

        public Task<WindowsDetectionResult> DetectAllAsync(
            IProgress<WindowsDetectionProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new WindowsDetectionProgress { Percentage = 100, Stage = "Complete", Message = "Done" });
            return Task.FromResult(AllResult);
        }

        public Task<IReadOnlyList<WindowsInstallation>> DetectOfflineWindowsAsync(
            IEnumerable<StoragePartition> partitions,
            IProgress<WindowsDetectionProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var list = OfflineByPartition is not null
                ? OfflineByPartition(partitions)
                : AllResult.OfflineInstallations;
            return Task.FromResult(list);
        }

        public Task<WindowsInstallation> ValidateManualWindowsFolderAsync(
            string folderPath,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ManualValidator is not null)
            {
                return Task.FromResult(ManualValidator(folderPath));
            }

            return Task.FromResult(new WindowsInstallation
            {
                Id = $"manual-{folderPath}",
                IsManualSelection = true,
                Confidence = WindowsDetectionConfidence.ValidInstallation,
                ConfidenceReason = "Verified manual Windows folder.",
                PartitionDisplay = "Drive (D:)",
                SystemInfo = new WindowsSystemInformation
                {
                    ProductName = "Windows 11 Pro",
                    Edition = "Professional",
                    DisplayVersion = "23H2",
                    Version = "10.0.22631.4460",
                    BuildNumber = "22631.4460",
                    Architecture = "x64",
                    SystemDrive = "D:",
                    WindowsDirectory = folderPath,
                    SystemDirectory = Path.Combine(folderPath, "System32"),
                    InstallationPath = folderPath
                }
            });
        }
    }

    private sealed class StubFolderPickerService(string? folderToReturn) : IFolderPickerService
    {
        public string? PickFolder(string title, string? initialDirectory = null) => folderToReturn;
    }

    private sealed class StubFolderLauncherService(bool succeed) : IFolderLauncherService
    {
        public int OpenCount { get; private set; }
        public bool TryOpenFolder(string folderPath, out string? errorMessage)
        {
            OpenCount++;
            errorMessage = succeed ? null : "Folder does not exist.";
            return succeed;
        }
    }

    private sealed class StubUserConfirmationService(
        ExistingDestinationChoice choice,
        bool confirmRestoration = true) : IUserConfirmationService
    {
        public int PromptCount { get; private set; }
        public int RestorePromptCount { get; private set; }
        public DriverRestorationConfirmationInfo? LastRestorationInfo { get; private set; }

        public ExistingDestinationChoice ConfirmExistingDestination(int conflictCount, string samplePath)
        {
            PromptCount++;
            return choice;
        }

        public bool ConfirmDriverRestoration(DriverRestorationConfirmationInfo info)
        {
            RestorePromptCount++;
            LastRestorationInfo = info;
            return confirmRestoration;
        }
    }

    private sealed class StubDriverRestorationService : IDriverRestorationService
    {
        public DriverBackupDiscoveryResult? DiscoveryResult { get; set; }
        public DriverRestorationOptions? LastOptions { get; private set; }
        public int RestoreCallCount { get; private set; }
        public Func<DriverRestorationOptions, IProgress<DriverRestorationProgress>?, CancellationToken, Task<DriverRestorationResult>>? RestoreHandler { get; set; }

        public Task<DriverBackupDiscoveryResult> DiscoverAndValidateBackupAsync(
            string backupDirectoryPath,
            bool verifySha256Hashes = true,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (DiscoveryResult is not null)
            {
                return Task.FromResult(DiscoveryResult);
            }

            return Task.FromResult(new DriverBackupDiscoveryResult
            {
                BackupRootPath = backupDirectoryPath,
                ValidationStatus = BackupValidationStatus.Valid,
                ValidationSummary = "Backup validated.",
                ComputerModel = "ThinkPad_T14",
                GeneratedUtc = DateTimeOffset.UtcNow,
                SourceWindowsPath = @"C:\Windows",
                IsOnlineSource = true
            });
        }

        public IReadOnlyList<DriverRestorationPackagePreview> EvaluateCompatibility(
            DriverBackupDiscoveryResult discoveryResult,
            WindowsInstallation targetWindows,
            IReadOnlyList<DriverPackageInfo>? existingInstalledPackages = null)
        {
            return discoveryResult.Packages.Select(p =>
            {
                var compatible = string.Equals(p.Architecture, targetWindows.SystemInfo.Architecture, StringComparison.OrdinalIgnoreCase);
                return new DriverRestorationPackagePreview
                {
                    Package = p,
                    Compatibility = new DriverCompatibilityEvaluation
                    {
                        PackageId = p.PackageId,
                        Status = compatible ? DriverCompatibilityStatus.Compatible : DriverCompatibilityStatus.Incompatible,
                        IsEligible = p.IsValidForRestoration && compatible,
                        Summary = compatible ? "Compatible" : "Architecture mismatch",
                        TargetArchitecture = targetWindows.SystemInfo.Architecture,
                        DriverArchitecture = p.Architecture
                    }
                };
            }).ToArray();
        }

        public Task<DriverRestorationResult> RestoreDriversAsync(
            DriverRestorationOptions options,
            IProgress<DriverRestorationProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            RestoreCallCount++;
            LastOptions = options;
            if (RestoreHandler is not null)
            {
                return RestoreHandler(options, progress, cancellationToken);
            }

            return Task.FromResult(new DriverRestorationResult
            {
                OverallStatus = OperationStatus.Success,
                TargetWindowsPath = options.TargetWindows.SystemInfo.WindowsDirectory,
                IsOnlineTarget = options.TargetWindows.IsCurrentWindows,
                RestorationMethodSummary = options.TargetWindows.IsCurrentWindows
                    ? "PnPUtil (pnputil.exe /add-driver /install)"
                    : "DISM Offline Servicing",
                TotalSelected = options.SelectedPackages.Count,
                InstalledCount = options.TargetWindows.IsCurrentWindows ? options.SelectedPackages.Count : 0,
                AddedToOfflineImageCount = options.TargetWindows.IsCurrentWindows ? 0 : options.SelectedPackages.Count,
                SummaryMessage = "Restored drivers."
            });
        }
    }

    private sealed class StubDriverExtractionService : IDriverExtractionService
    {
        public IReadOnlyList<string> ConflictsToReturn { get; set; } = Array.Empty<string>();
        public DriverExtractionRequest? LastRequest { get; private set; }
        public Func<DriverExtractionRequest, IProgress<DriverExtractionProgress>?, CancellationToken, Task<DriverExtractionResult>>? ExtractHandler { get; set; }

        public IReadOnlyList<string> DetectExistingConflicts(DriverExtractionRequest request) => ConflictsToReturn;

        public Task<DriverExtractionResult> ExtractDriversAsync(
            DriverExtractionRequest request,
            IProgress<DriverExtractionProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            if (ExtractHandler is not null)
            {
                return ExtractHandler(request, progress, cancellationToken);
            }

            return Task.FromResult(new DriverExtractionResult
            {
                Status = OperationStatus.Success,
                DestinationRoot = request.DestinationRoot,
                TotalRequested = request.Packages.Count,
                SucceededCount = request.Packages.Count,
                SummaryMessage = $"Extracted {request.Packages.Count} package(s)."
            });
        }
    }

    private sealed class StubSaveFilePickerService(string? fileToReturn) : ISaveFilePickerService
    {
        public string? PickSaveFile(string title, string filter, string defaultFileName) => fileToReturn;
    }

    private sealed class StubClipboardService : IClipboardService
    {
        public string? CopiedText { get; private set; }
        public void SetText(string text) => CopiedText = text;
    }

    private sealed class StubDriverScanningService : IDriverScanningService
    {
        public Func<WindowsInstallation, IProgress<DriverScanProgress>?, CancellationToken, Task<DriverScanResult>>? ScanHandler { get; set; }

        public Task<DriverScanResult> ScanDriversAsync(
            WindowsInstallation target,
            IProgress<DriverScanProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (ScanHandler is not null)
            {
                return ScanHandler(target, progress, cancellationToken);
            }

            return Task.FromResult(new DriverScanResult
            {
                TargetWindowsPath = target.SystemInfo.WindowsDirectory,
                IsOnlineTarget = target.IsCurrentWindows,
                SummaryMessage = "Stub scan complete"
            });
        }
    }

    private static DriversWorkspaceViewModel CreateViewModel(
        string? pickedFolder = null,
        bool openFolderSucceeds = true,
        string? saveLogPath = null,
        StubClipboardService? clipboard = null,
        StubWindowsDetectionService? detectionService = null,
        StubDriverScanningService? scanningService = null,
        StubDriverExtractionService? extractionService = null,
        StubDriverRestorationService? restorationService = null,
        StubUserConfirmationService? confirmationService = null,
        StubFolderLauncherService? launcherService = null)
    {
        var detector = detectionService ?? new StubWindowsDetectionService();
        return new DriversWorkspaceViewModel(
            new NullAppLogger(),
            new StubEnvironmentInfoService(),
            new StubStorageDiscoveryService(detector.AllResult.Storage),
            detector,
            scanningService ?? new StubDriverScanningService(),
            extractionService ?? new StubDriverExtractionService(),
            restorationService ?? new StubDriverRestorationService(),
            new StubFolderPickerService(pickedFolder),
            launcherService ?? new StubFolderLauncherService(openFolderSucceeds),
            new StubSaveFilePickerService(saveLogPath),
            clipboard ?? new StubClipboardService(),
            confirmationService ?? new StubUserConfirmationService(ExistingDestinationChoice.Cancel));
    }

    private static IReadOnlyList<DriverPackageItem> CreateExplicitUiTestPackages() =>
    [
        new()
        {
            Id = "ui-test-1",
            DriverName = "Intel(R) UHD Graphics",
            Manufacturer = "Intel",
            Provider = "Intel Corporation",
            Version = "31.0.101.5186",
            Date = "2024-01-18",
            Category = DriverCategory.Display,
            DriverClass = "Display",
            InfName = "oem12.inf",
            OriginalInfName = "iigd_dch.inf",
            ClassGuid = "{4d36e968-e325-11ce-bfc1-08002be10318}",
            Architecture = "x64",
            SizeBytes = 648_000_000,
            PackageSource = "DriverStore",
            PackageLocation = @"C:\Windows\System32\DriverStore\FileRepository\iigd_dch.inf_amd64_test",
            DigitalSignature = "Signed",
            HardwareIds = [@"PCI\VEN_8086&DEV_9A49", @"PCI\VEN_8086&DEV_9A40"],
            IncludedFiles = ["iigd_dch.inf", "iigd_dch.cat", "igdkmd64.sys"],
            Status = DriverAnalysisStatus.Extractable
        },
        new()
        {
            Id = "ui-test-2",
            DriverName = "Realtek High Definition Audio",
            Manufacturer = "Realtek",
            Provider = "Realtek Semiconductor Corp.",
            Version = "6.0.9605.1",
            Date = "2023-11-14",
            Category = DriverCategory.Audio,
            InfName = "oem18.inf",
            OriginalInfName = "hdxrt.inf",
            Architecture = "x64",
            SizeBytes = 142_000_000,
            PackageSource = "DriverStore",
            HardwareIds = [@"HDAUDIO\FUNC_01&VEN_10EC&DEV_0256"],
            IncludedFiles = ["hdxrt.inf", "rtkvhd64.sys"],
            Status = DriverAnalysisStatus.Analyzed
        },
        new()
        {
            Id = "ui-test-3",
            DriverName = "Incomplete USB Controller",
            Manufacturer = "Qualcomm",
            Version = "1.0.0.1",
            Date = "2024-03-01",
            Category = DriverCategory.USB,
            InfName = "oem44.inf",
            Architecture = "ARM64",
            SizeBytes = 2_500_000,
            PackageSource = "Windows INF",
            HardwareIds = [@"ACPI\QCOM0A12"],
            Status = DriverAnalysisStatus.FailedAnalysis
        }
    ];

    [Fact]
    public void InitialState_StartsEmptyWithoutFakeDriversOrLogs_AndDisablesUnimplementedActions()
    {
        var vm = CreateViewModel();

        Assert.Equal(0, vm.TotalDriversCount);
        Assert.Equal(0, vm.FilteredDriversCount);
        Assert.Empty(vm.ActivityLogs);
        Assert.Null(vm.SelectedDriver);
        Assert.True(vm.IsCurrentWindowsMode);
        Assert.False(vm.IsOfflineModeSelected);

        Assert.False(vm.StartScanCommand.CanExecute(null));
        Assert.False(vm.StopScanCommand.CanExecute(null));
        Assert.False(vm.ExtractAllCommand.CanExecute(null));
        Assert.False(vm.ExtractSelectedCommand.CanExecute(null));
        Assert.False(vm.SaveLogCommand.CanExecute(null));
        Assert.False(vm.CopyLogCommand.CanExecute(null));
        Assert.False(vm.ClearActivityLogCommand.CanExecute(null));
        Assert.False(vm.IsSourceFilterEnabled);
    }

    [Fact]
    public void TargetDropdownModels_ToStringReturnsFriendlyDisplayName()
    {
        var partition = new StoragePartitionItem
        {
            Id = "p0",
            DisplayName = "Disk 0 — Partition 2 (C:) — NTFS — 120 GB"
        };
        var os = new WindowsInstallationItem
        {
            Id = "os0",
            DisplayName = "Windows 11 Pro — Build 22631 — x64"
        };

        Assert.Equal("Disk 0 — Partition 2 (C:) — NTFS — 120 GB", partition.ToString());
        Assert.Equal("Windows 11 Pro — Build 22631 — x64", os.ToString());
    }

    [Fact]
    public async Task OnNavigatedToAsync_PopulatesCurrentAndOfflineWindows_AndUpdatesMetadataWhenSwitchingModesOrInstallations()
    {
        var partC = new StoragePartition
        {
            Id = "disk0-part2",
            DiskNumber = 0,
            PartitionNumber = 2,
            DriveLetter = "C:",
            RootPath = @"C:\",
            FileSystem = "NTFS",
            TotalSizeBytes = 128_000_000_000,
            IsAccessible = true
        };
        var partD = new StoragePartition
        {
            Id = "disk1-part1",
            DiskNumber = 1,
            PartitionNumber = 1,
            DriveLetter = "D:",
            RootPath = @"D:\",
            FileSystem = "NTFS",
            TotalSizeBytes = 256_000_000_000,
            IsAccessible = true
        };
        var partData = new StoragePartition
        {
            Id = "disk1-part2",
            DiskNumber = 1,
            PartitionNumber = 2,
            DriveLetter = "E:",
            RootPath = @"E:\",
            FileSystem = "NTFS",
            TotalSizeBytes = 512_000_000_000,
            IsAccessible = true
        };

        var currentOs = new WindowsInstallation
        {
            Id = "current-c",
            IsCurrentWindows = true,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            ConfidenceReason = "Verified live OS.",
            PartitionId = partC.Id,
            PartitionDisplay = partC.DisplayName,
            SystemInfo = new WindowsSystemInformation
            {
                ProductName = "Windows 11 Pro",
                Edition = "Professional",
                Version = "10.0.22631.4460",
                BuildNumber = "22631.4460",
                Architecture = "x64",
                SystemDrive = "C:",
                WindowsDirectory = @"C:\Windows",
                InstallationPath = @"C:\Windows"
            }
        };

        var offlineOsD1 = new WindowsInstallation
        {
            Id = "offline-d1",
            IsCurrentWindows = false,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            ConfidenceReason = "Verified offline Windows 10 OS.",
            PartitionId = partD.Id,
            PartitionDisplay = partD.DisplayName,
            SystemInfo = new WindowsSystemInformation
            {
                ProductName = "Windows 10 Enterprise",
                Edition = "Enterprise",
                Version = "10.0.19045.3803",
                BuildNumber = "19045.3803",
                Architecture = "x64",
                SystemDrive = "D:",
                WindowsDirectory = @"D:\Windows",
                InstallationPath = @"D:\Windows"
            }
        };

        var offlineOsD2 = new WindowsInstallation
        {
            Id = "offline-d2",
            IsCurrentWindows = false,
            Confidence = WindowsDetectionConfidence.PossibleInstallation,
            ConfidenceReason = "Secondary installation candidate.",
            PartitionId = partD.Id,
            PartitionDisplay = partD.DisplayName,
            SystemInfo = new WindowsSystemInformation
            {
                ProductName = "Windows Server 2022",
                Edition = "ServerStandard",
                Version = "10.0.20348.2400",
                BuildNumber = "20348.2400",
                Architecture = "ARM64",
                SystemDrive = "D:",
                WindowsDirectory = @"D:\WindowsServer",
                InstallationPath = @"D:\WindowsServer"
            }
        };

        var detection = new StubWindowsDetectionService
        {
            AllResult = new WindowsDetectionResult
            {
                CurrentInstallation = currentOs,
                OfflineInstallations = [offlineOsD1, offlineOsD2],
                Storage = new StorageDiscoveryResult
                {
                    Partitions = [partC, partD, partData]
                }
            },
            OfflineByPartition = parts => parts.Any(p => p.Id == partD.Id) ? [offlineOsD1, offlineOsD2] : []
        };

        var vm = CreateViewModel(detectionService: detection);
        await vm.OnNavigatedToAsync();

        // Scenario 1 & 12: Current Windows mode auto-populated cleanly
        Assert.True(vm.IsCurrentWindowsMode);
        Assert.Equal("Windows 11 Pro", vm.SelectedWindowsEdition);
        Assert.Equal("22631.4460", vm.SelectedWindowsBuild);
        Assert.Equal(@"C:\Windows", vm.SelectedWindowsPath);

        // Scenario 12: Switch to Offline mode -> selects D: and shows Windows 10 Enterprise (no stale C: data)
        vm.SelectedScanMode = DriverScanMode.OfflineWindows;
        Assert.Equal(partD.Id, vm.SelectedPartition?.Id);
        Assert.Equal("Windows 10 Enterprise", vm.SelectedWindowsEdition);
        Assert.Equal(@"D:\Windows", vm.SelectedWindowsPath);

        // Scenario 14: Selecting another installation updates all displayed metadata
        vm.SelectedInstallation = vm.AvailableInstallations.First(i => i.Id == offlineOsD2.Id);
        Assert.Equal("Windows Server 2022", vm.SelectedWindowsEdition);
        Assert.Equal("10.0.20348.2400", vm.SelectedWindowsVersion);
        Assert.Equal("20348.2400", vm.SelectedWindowsBuild);
        Assert.Equal("ARM64", vm.SelectedWindowsArchitecture);
        Assert.Equal(@"D:\WindowsServer", vm.SelectedWindowsPath);

        // Switching to E: (no Windows) clears stale offline installation cleanly
        vm.SelectedPartition = vm.AvailablePartitions.First(p => p.Id == partData.Id);
        await Task.Delay(50);

        Assert.Null(vm.SelectedInstallation);
        Assert.Equal("Not Detected", vm.SelectedWindowsPath);
        Assert.Contains("No Windows installation detected", vm.TargetValidationMessage);

        // Switching back to Current Windows restores live OS cleanly
        vm.SelectedScanMode = DriverScanMode.CurrentWindows;
        Assert.Equal("Windows 11 Pro", vm.SelectedWindowsEdition);
        Assert.Equal(@"C:\Windows", vm.SelectedWindowsPath);
    }

    [Fact]
    public async Task ManualFolderValidation_RejectsInvalidFolderWithoutSubstitutingAnotherPath()
    {
        var detection = new StubWindowsDetectionService
        {
            ManualValidator = path => new WindowsInstallation
            {
                Id = "manual-invalid",
                IsManualSelection = true,
                Confidence = WindowsDetectionConfidence.NotAWindowsInstallation,
                ConfidenceReason = $"'{path}' does not contain System32, System32\\Config, or INF directories.",
                PartitionDisplay = path,
                SystemInfo = new WindowsSystemInformation
                {
                    WindowsDirectory = path,
                    InstallationPath = path
                }
            }
        };

        var vm = CreateViewModel(pickedFolder: @"E:\RandomFolder", detectionService: detection);
        await vm.ValidateAndSelectManualFolderAsync(@"E:\RandomFolder");

        Assert.True(vm.IsOfflineModeSelected);
        Assert.Equal(@"E:\RandomFolder", vm.SelectedWindowsPath);
        Assert.Equal(WindowsDetectionConfidence.NotAWindowsInstallation, vm.ActiveTargetConfidence);
        Assert.False(vm.HasValidTargetSelected);
        Assert.Contains("does not contain System32", vm.TargetValidationMessage);
    }

    [Fact]
    public void SearchAndFilters_SupportNameInfHardwareIdAndFacets()
    {
        var vm = CreateViewModel();
        vm.LoadPackages(CreateExplicitUiTestPackages());

        Assert.Equal(3, vm.TotalDriversCount);
        Assert.Equal(3, vm.FilteredDriversCount);
        Assert.True(vm.IsSourceFilterEnabled);

        vm.SearchText = "VEN_10EC";
        Assert.Single(vm.FilteredDrivers);
        Assert.Equal("oem18.inf", vm.FilteredDrivers[0].InfName);

        vm.SearchText = "oem44.inf";
        Assert.Single(vm.FilteredDrivers);
        Assert.Equal("Qualcomm", vm.FilteredDrivers[0].Manufacturer);

        vm.ClearFiltersCommand.Execute(null);
        Assert.Equal(3, vm.FilteredDriversCount);

        vm.SelectedCategory = DriverCategory.Display;
        Assert.Single(vm.FilteredDrivers);

        vm.ClearFiltersCommand.Execute(null);
        vm.SelectedArchitecture = "ARM64";
        Assert.Single(vm.FilteredDrivers);

        vm.ClearFiltersCommand.Execute(null);
        vm.SelectedManufacturer = "Intel";
        Assert.Single(vm.FilteredDrivers);
    }

    [Fact]
    public void ClickableStatistics_FilterAndToggleStatusProperly()
    {
        var vm = CreateViewModel();
        vm.LoadPackages(CreateExplicitUiTestPackages());

        Assert.Equal(3, vm.TotalDriversCount);
        Assert.Equal(2, vm.AnalyzedDriversCount);
        Assert.Equal(1, vm.ExtractableDriversCount);
        Assert.Equal(1, vm.FailedAnalysisCount);

        vm.FilterByStatisticCommand.Execute("FailedAnalysis");
        Assert.Equal(DriverAnalysisStatus.FailedAnalysis, vm.SelectedStatus);
        Assert.True(vm.IsFailedFilterActive);
        Assert.Single(vm.FilteredDrivers);

        vm.FilterByStatisticCommand.Execute("FailedAnalysis");
        Assert.Equal(DriverAnalysisStatus.All, vm.SelectedStatus);
        Assert.True(vm.IsTotalFilterActive);
        Assert.Equal(3, vm.FilteredDriversCount);

        vm.FilterByStatisticCommand.Execute("Extractable");
        Assert.Equal(DriverAnalysisStatus.Extractable, vm.SelectedStatus);
        Assert.True(vm.IsExtractableFilterActive);
        Assert.Single(vm.FilteredDrivers);
    }

    [Fact]
    public void RowSelection_AndDetailsMetadata_WorkProperly()
    {
        var vm = CreateViewModel();
        vm.LoadPackages(CreateExplicitUiTestPackages());

        vm.SelectAllCommand.Execute(null);
        Assert.Equal(3, vm.SelectedDriversCount);
        Assert.True(vm.IsAllFilteredSelected);

        vm.FilteredDrivers[0].IsSelected = false;
        Assert.Equal(2, vm.SelectedDriversCount);
        Assert.False(vm.IsAllFilteredSelected);

        vm.DeselectAllCommand.Execute(null);
        Assert.Equal(0, vm.SelectedDriversCount);

        var selected = vm.FilteredDrivers[0];
        vm.SelectedDriver = selected;
        Assert.Equal(2, vm.SelectedDriver.HardwareIds.Count);
        Assert.Equal(3, vm.SelectedDriver.IncludedFiles.Count);
        Assert.Equal("Hide Details", vm.DetailsToggleButtonText);

        vm.ToggleDetailsCommand.Execute(null);
        Assert.False(vm.IsDetailsVisible);
        Assert.Equal("Show Details", vm.DetailsToggleButtonText);
    }

    [Fact]
    public async Task ExtractionOptions_AndBrowseWindows_UpdateStateAndActivityLog()
    {
        var clipboard = new StubClipboardService();
        var tempLogFile = Path.Combine(Path.GetTempPath(), $"itshop-log-test-{Guid.NewGuid():N}.log");

        try
        {
            var vm = CreateViewModel(
                pickedFolder: @"D:\Windows",
                openFolderSucceeds: false,
                saveLogPath: tempLogFile,
                clipboard: clipboard);

            await vm.ValidateAndSelectManualFolderAsync(@"D:\Windows");
            Assert.True(vm.IsOfflineModeSelected);
            Assert.Equal(@"D:\Windows", vm.SelectedWindowsPath);
            Assert.Equal("Drive (D:)", vm.SelectedWindowsPartition);

            Assert.True(vm.PreservePackageStructure);
            Assert.True(vm.VerifyExtractedFiles);
            Assert.Contains("<Manufacturer>", vm.BackupStructurePreview);
            vm.PreservePackageStructure = false;
            Assert.DoesNotContain("<Manufacturer>", vm.BackupStructurePreview);

            vm.OpenBackupFolderCommand.Execute(null);
            Assert.True(vm.SaveLogCommand.CanExecute(null));
            Assert.True(vm.CopyLogCommand.CanExecute(null));

            vm.CopyLogCommand.Execute(null);
            Assert.False(string.IsNullOrWhiteSpace(clipboard.CopiedText));

            vm.SaveLogCommand.Execute(null);
            Assert.True(File.Exists(tempLogFile));

            vm.ToggleActivityLogCommand.Execute(null);
            Assert.False(vm.IsActivityLogExpanded);

            vm.ClearActivityLogCommand.Execute(null);
            Assert.Empty(vm.ActivityLogs);
            Assert.False(vm.ClearActivityLogCommand.CanExecute(null));
        }
        finally
        {
            if (File.Exists(tempLogFile))
            {
                File.Delete(tempLogFile);
            }
        }
    }

    [Fact]
    public async Task StartScanAsync_PopulatesDrivers_LogsLimitations_AndUpdatesSourceFilter()
    {
        var detectionService = new StubWindowsDetectionService
        {
            AllResult = new WindowsDetectionResult
            {
                OfflineInstallations =
                [
                    new WindowsInstallation
                    {
                        Id = "offline-d",
                        IsCurrentWindows = false,
                        PartitionId = "part-d",
                        PartitionDisplay = "Data (D:)",
                        Confidence = WindowsDetectionConfidence.ValidInstallation,
                        ConfidenceReason = "Offline Windows 11 detected.",
                        SystemInfo = new WindowsSystemInformation
                        {
                            ProductName = "Windows 11 Pro",
                            WindowsDirectory = @"D:\Windows",
                            Architecture = "x64"
                        }
                    }
                ],
                Storage = new StorageDiscoveryResult
                {
                    Partitions =
                    [
                        new StoragePartition
                        {
                            Id = "part-d",
                            DriveLetter = "D:",
                            RootPath = @"D:\",
                            IsAccessible = true
                        }
                    ]
                }
            }
        };

        var scanningService = new StubDriverScanningService
        {
            ScanHandler = (target, progress, _) =>
            {
                progress?.Report(new DriverScanProgress
                {
                    Percentage = 50,
                    Stage = "Scanning DriverStore",
                    DiscoveredCount = 2,
                    TotalCount = 2,
                    Message = "Scanning packages..."
                });

                return Task.FromResult(new DriverScanResult
                {
                    TargetWindowsPath = target.SystemInfo.WindowsDirectory,
                    IsOnlineTarget = false,
                    Elapsed = TimeSpan.FromSeconds(2),
                    Limitations = ["Offline signature trust is not host-verified."],
                    SummaryMessage = "Discovered 2 driver package(s).",
                    Packages =
                    [
                        new DriverPackageInfo
                        {
                            Id = "pkg-1",
                            DriverName = "NVIDIA GeForce RTX",
                            InfName = "oem4.inf",
                            OriginalInfName = "nv_dispwi.inf",
                            ProviderName = "NVIDIA",
                            ManufacturerName = "NVIDIA",
                            Version = "32.0.15.6094",
                            Date = "08/14/2024",
                            Category = DriverPackageCategory.Display,
                            DriverClass = "Display",
                            Architecture = "x64",
                            PackageSource = "DriverStore",
                            Status = DriverPackageStatus.Extractable
                        },
                        new DriverPackageInfo
                        {
                            Id = "pkg-2",
                            DriverName = "Fallback INF Package",
                            InfName = "oem9.inf",
                            OriginalInfName = "oem9.inf",
                            ProviderName = "Contoso",
                            ManufacturerName = "Contoso",
                            Version = "1.0.0.0",
                            Date = "01/01/2024",
                            Category = DriverPackageCategory.Other,
                            DriverClass = "Other",
                            Architecture = "x64",
                            PackageSource = "Windows INF",
                            Status = DriverPackageStatus.Analyzed
                        }
                    ]
                });
            }
        };

        var vm = CreateViewModel(detectionService: detectionService, scanningService: scanningService);
        await vm.RefreshDetectionAsync();
        vm.SelectedScanMode = DriverScanMode.OfflineWindows;

        Assert.True(vm.StartScanCommand.CanExecute(null));
        Assert.Equal("Start Scan", vm.StartScanButtonText);

        await vm.StartScanAsync();

        Assert.Equal(2, vm.TotalDriversCount);
        Assert.Equal(100, vm.ScanProgress);
        Assert.Equal("Refresh Scan", vm.StartScanButtonText);
        Assert.True(vm.IsSourceFilterEnabled);
        Assert.Contains("DriverStore", vm.SourceOptions);
        Assert.Contains("Windows INF", vm.SourceOptions);
        Assert.Contains(vm.ActivityLogs, l => l.Operation == "Offline Scope");

        vm.SelectedSource = "Windows INF";
        Assert.Single(vm.FilteredDrivers);
        Assert.Equal("Fallback INF Package", vm.FilteredDrivers[0].DriverName);

        // Switching back to CurrentWindows (unavailable in this stub) clears stale offline drivers.
        vm.SelectedScanMode = DriverScanMode.CurrentWindows;
        Assert.Empty(vm.AllDrivers);
        Assert.Equal("Start Scan", vm.StartScanButtonText);
    }

    [Fact]
    public async Task StopScanCommand_CancelsActiveScanCleanly()
    {
        var scanStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var detectionService = new StubWindowsDetectionService
        {
            AllResult = new WindowsDetectionResult
            {
                CurrentInstallation = new WindowsInstallation
                {
                    Id = "current",
                    IsCurrentWindows = true,
                    Confidence = WindowsDetectionConfidence.ValidInstallation,
                    ConfidenceReason = "Current Windows valid.",
                    SystemInfo = new WindowsSystemInformation
                    {
                        ProductName = "Windows 11",
                        WindowsDirectory = @"C:\Windows"
                    }
                }
            }
        };

        var scanningService = new StubDriverScanningService
        {
            ScanHandler = async (target, _, ct) =>
            {
                scanStarted.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return new DriverScanResult { TargetWindowsPath = target.SystemInfo.WindowsDirectory };
            }
        };

        var vm = CreateViewModel(detectionService: detectionService, scanningService: scanningService);
        await vm.RefreshDetectionAsync();

        var scanTask = vm.StartScanAsync();
        await scanStarted.Task;

        Assert.True(vm.IsScanning);
        Assert.True(vm.StopScanCommand.CanExecute(null));

        vm.StopScanCommand.Execute(null);
        await scanTask;

        Assert.False(vm.IsScanning);
        Assert.Equal("Scan Cancelled", vm.ScanStatusText);
        Assert.Empty(vm.AllDrivers);
    }

    [Fact]
    public async Task ExtractionCommands_SupportAllSelectedCategoryOverwriteConfirmationAndCancel()
    {
        var detectionService = new StubWindowsDetectionService
        {
            AllResult = new WindowsDetectionResult
            {
                CurrentInstallation = new WindowsInstallation
                {
                    Id = "current",
                    IsCurrentWindows = true,
                    Confidence = WindowsDetectionConfidence.ValidInstallation,
                    ConfidenceReason = "Current Windows valid.",
                    SystemInfo = new WindowsSystemInformation
                    {
                        ProductName = "Windows 11",
                        WindowsDirectory = @"C:\Windows"
                    }
                }
            }
        };

        var scanningService = new StubDriverScanningService
        {
            ScanHandler = (target, _, _) => Task.FromResult(new DriverScanResult
            {
                TargetWindowsPath = target.SystemInfo.WindowsDirectory,
                IsOnlineTarget = true,
                Packages =
                [
                    new DriverPackageInfo
                    {
                        Id = "d1",
                        DriverName = "Display Driver",
                        InfName = "oem1.inf",
                        Category = DriverPackageCategory.Display,
                        Status = DriverPackageStatus.Extractable
                    },
                    new DriverPackageInfo
                    {
                        Id = "d2",
                        DriverName = "Network Driver",
                        InfName = "oem2.inf",
                        Category = DriverPackageCategory.Network,
                        Status = DriverPackageStatus.Extractable
                    }
                ]
            })
        };

        var extractionService = new StubDriverExtractionService();
        var confirmation = new StubUserConfirmationService(ExistingDestinationChoice.Cancel);
        var launcher = new StubFolderLauncherService(succeed: true);

        var vm = CreateViewModel(
            detectionService: detectionService,
            scanningService: scanningService,
            extractionService: extractionService,
            confirmationService: confirmation,
            launcherService: launcher);

        await vm.RefreshDetectionAsync();
        await vm.StartScanAsync();

        Assert.True(vm.ExtractAllCommand.CanExecute(null));
        Assert.False(vm.ExtractSelectedCommand.CanExecute(null));
        vm.SelectedExtractionCategory = DriverCategory.Display;
        Assert.True(vm.ExtractByCategoryCommand.CanExecute(null));

        // Conflict + user cancels -> extraction does not invoke ExtractDriversAsync
        extractionService.ConflictsToReturn = [@"C:\Backup\oem1.inf"];
        await vm.ExtractAllAsync();
        Assert.Equal(1, confirmation.PromptCount);
        Assert.Null(extractionService.LastRequest);

        // No conflicts + Extract Selected + OpenFolderOnCompletion
        extractionService.ConflictsToReturn = Array.Empty<string>();
        vm.OpenFolderOnCompletion = true;
        vm.AllDrivers[0].IsSelected = true;
        Assert.True(vm.ExtractSelectedCommand.CanExecute(null));

        await vm.ExtractSelectedAsync();
        Assert.NotNull(extractionService.LastRequest);
        Assert.Equal(DriverExtractionMode.Selected, extractionService.LastRequest!.Mode);
        Assert.Single(extractionService.LastRequest.Packages);
        Assert.Equal(1, vm.ExtractionSucceededCount);
        Assert.Equal(1, launcher.OpenCount);

        // Extract By Category
        vm.SelectedExtractionCategory = DriverCategory.Network;
        await vm.ExtractByCategoryAsync();
        Assert.Equal(DriverExtractionMode.ByCategory, extractionService.LastRequest!.Mode);
        Assert.Equal(DriverPackageCategory.Network, extractionService.LastRequest.CategoryFilter);
    }

    [Fact]
    public async Task CancelExtractionCommand_CancelsActiveExtractionCleanly()
    {
        var extractStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var detectionService = new StubWindowsDetectionService
        {
            AllResult = new WindowsDetectionResult
            {
                CurrentInstallation = new WindowsInstallation
                {
                    Id = "current",
                    IsCurrentWindows = true,
                    Confidence = WindowsDetectionConfidence.ValidInstallation,
                    ConfidenceReason = "Current Windows valid.",
                    SystemInfo = new WindowsSystemInformation
                    {
                        ProductName = "Windows 11",
                        WindowsDirectory = @"C:\Windows"
                    }
                }
            }
        };

        var extractionService = new StubDriverExtractionService
        {
            ExtractHandler = async (req, _, ct) =>
            {
                extractStarted.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return new DriverExtractionResult { DestinationRoot = req.DestinationRoot };
            }
        };

        var vm = CreateViewModel(detectionService: detectionService, extractionService: extractionService);
        await vm.RefreshDetectionAsync();
        vm.LoadPackages(CreateExplicitUiTestPackages());

        var extractTask = vm.ExtractAllAsync();
        await extractStarted.Task;

        Assert.True(vm.IsExtracting);
        Assert.True(vm.CancelExtractionCommand.CanExecute(null));

        vm.CancelExtractionCommand.Execute(null);
        await extractTask;

        Assert.False(vm.IsExtracting);
        Assert.Equal("Extraction Cancelled", vm.ScanStatusText);
    }

    [Fact]
    public async Task ExtractionSummary_PopulatesCategoryBreakdownVerifiedDeduplicationAndBackupLocation()
    {
        var detectionService = new StubWindowsDetectionService
        {
            AllResult = new WindowsDetectionResult
            {
                CurrentInstallation = new WindowsInstallation
                {
                    Id = "current",
                    IsCurrentWindows = true,
                    Confidence = WindowsDetectionConfidence.ValidInstallation,
                    ConfidenceReason = "Current Windows valid.",
                    SystemInfo = new WindowsSystemInformation
                    {
                        ProductName = "Windows 11",
                        WindowsDirectory = @"C:\Windows"
                    }
                }
            }
        };

        var extractionService = new StubDriverExtractionService
        {
            ExtractHandler = (req, _, _) => Task.FromResult(new DriverExtractionResult
            {
                Status = OperationStatus.Success,
                DestinationRoot = req.DestinationRoot,
                BackupRootPath = Path.Combine(req.DestinationRoot, "ThinkPad_X1"),
                ManifestPath = Path.Combine(req.DestinationRoot, "ThinkPad_X1", "Backup_Info", "Manifest.json"),
                ComputerModelName = "ThinkPad_X1",
                TotalRequested = 4,
                UniquePackagesCount = 3,
                DuplicatePackagesAvoided = 1,
                SucceededCount = 3,
                VerifiedCount = 2,
                IncompleteCount = 1,
                FailedCount = 0,
                CategoryCount = 2,
                CategoryBreakdown =
                [
                    new CategoryExtractionSummary { CategoryFolder = "01 - Display", PackageCount = 2 },
                    new CategoryExtractionSummary { CategoryFolder = "02 - Net", PackageCount = 1 }
                ],
                SummaryMessage = "Extracted 3/3 unique package(s) into 2 categories."
            })
        };

        var vm = CreateViewModel(detectionService: detectionService, extractionService: extractionService);
        await vm.RefreshDetectionAsync();
        vm.LoadPackages(CreateExplicitUiTestPackages());

        Assert.Contains("<Computer_Model>\\<NN - Category>\\<Package_Folder>", vm.BackupStructurePreview);

        await vm.ExtractAllAsync();

        Assert.Equal(2, vm.ExtractionCategoriesCount);
        Assert.Equal(2, vm.ExtractionVerifiedCount);
        Assert.Equal(1, vm.ExtractionIncompleteCount);
        Assert.Equal(1, vm.ExtractionDuplicatesAvoidedCount);
        Assert.True(vm.HasCategoryBreakdown);
        Assert.Equal(2, vm.ExtractionCategoryBreakdown.Count);
        Assert.Equal("01 - Display", vm.ExtractionCategoryBreakdown[0].CategoryFolder);
        Assert.True(vm.HasExtractionBackupLocation);
        Assert.EndsWith("ThinkPad_X1", vm.ExtractionBackupLocationText);
    }

    [Fact]
    public async Task RestoreWorkflow_LoadsBackupEvaluatesCompatibilityAndRequiresConfirmationBeforeRestore()
    {
        var detectionService = new StubWindowsDetectionService
        {
            AllResult = new WindowsDetectionResult
            {
                CurrentInstallation = new WindowsInstallation
                {
                    Id = "online-win11",
                    IsCurrentWindows = true,
                    Confidence = WindowsDetectionConfidence.ValidInstallation,
                    SystemInfo = new WindowsSystemInformation
                    {
                        ProductName = "Windows 11 Pro",
                        Version = "10.0.22631",
                        Architecture = "x64",
                        WindowsDirectory = @"C:\Windows",
                        SystemDirectory = @"C:\Windows\System32",
                        InstallationPath = @"C:\Windows"
                    }
                }
            }
        };

        var restorationService = new StubDriverRestorationService
        {
            DiscoveryResult = new DriverBackupDiscoveryResult
            {
                BackupRootPath = @"D:\DriverBackups\ThinkPad_X1",
                ValidationStatus = BackupValidationStatus.Valid,
                ValidationSummary = "Verified 2 package(s).",
                ComputerModel = "ThinkPad_X1",
                GeneratedUtc = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero),
                SourceWindowsPath = @"C:\Windows",
                IsOnlineSource = true,
                UniquePackagesCount = 2,
                VerifiedPackagesCount = 2,
                CategoriesCount = 2,
                Categories =
                [
                    new CategoryExtractionSummary { CategoryFolder = "01 - Display", PackageCount = 1 },
                    new CategoryExtractionSummary { CategoryFolder = "02 - Network", PackageCount = 1 }
                ],
                Packages =
                [
                    new BackupDiscoveryPackage
                    {
                        PackageId = "pkg-display",
                        DriverName = "Intel Iris Xe Graphics",
                        Category = DriverPackageCategory.Display,
                        OriginalInf = "iigd_dch.inf",
                        InfPath = @"D:\DriverBackups\ThinkPad_X1\01 - Display\iigd_dch\iigd_dch.inf",
                        FullPackagePath = @"D:\DriverBackups\ThinkPad_X1\01 - Display\iigd_dch",
                        Architecture = "x64",
                        Version = "31.0.101.5186",
                        IsValidForRestoration = true,
                        IsVerified = true
                    },
                    new BackupDiscoveryPackage
                    {
                        PackageId = "pkg-arm",
                        DriverName = "Qualcomm ARM64 Adapter",
                        Category = DriverPackageCategory.Network,
                        OriginalInf = "qcwlan.inf",
                        InfPath = @"D:\DriverBackups\ThinkPad_X1\02 - Network\qcwlan\qcwlan.inf",
                        FullPackagePath = @"D:\DriverBackups\ThinkPad_X1\02 - Network\qcwlan",
                        Architecture = "ARM64",
                        Version = "1.0.0.5",
                        IsValidForRestoration = true,
                        IsVerified = true
                    }
                ]
            }
        };

        var declinedConfirmation = new StubUserConfirmationService(ExistingDestinationChoice.Cancel, confirmRestoration: false);
        var vm = CreateViewModel(
            detectionService: detectionService,
            restorationService: restorationService,
            confirmationService: declinedConfirmation);

        await vm.RefreshDetectionAsync();
        vm.ActiveWorkspaceTab = DriversWorkspaceTab.RestoreDrivers;
        vm.RestoreBackupPath = @"D:\DriverBackups\ThinkPad_X1";

        await vm.LoadBackupAsync();

        Assert.True(vm.IsRestoreTabActive);
        Assert.Equal("ThinkPad_X1", vm.BackupComputerModelText);
        Assert.Equal(2, vm.BackupPackagesCount);
        Assert.Equal(1, vm.CompatibleBackupPackagesCount);
        Assert.Equal(1, vm.IncompatibleBackupPackagesCount);

        await vm.RestoreAllAsync();
        Assert.Equal(1, declinedConfirmation.RestorePromptCount);
        Assert.Equal(0, restorationService.RestoreCallCount);

        var acceptedConfirmation = new StubUserConfirmationService(ExistingDestinationChoice.Cancel, confirmRestoration: true);
        restorationService.RestoreHandler = (opts, _, _) => Task.FromResult(new DriverRestorationResult
        {
            OverallStatus = OperationStatus.PartialSuccess,
            TargetWindowsPath = opts.TargetWindows.SystemInfo.WindowsDirectory,
            IsOnlineTarget = true,
            RestorationMethodSummary = "PnPUtil (pnputil.exe /add-driver /install)",
            TotalSelected = 2,
            InstalledCount = 1,
            SkippedCount = 1,
            SummaryMessage = "Installed 1, skipped 1 incompatible.",
            PackageResults =
            [
                new DriverPackageRestorationResult
                {
                    PackageId = "pkg-display",
                    OriginalInf = "iigd_dch.inf",
                    Status = DriverPackageRestorationStatus.Installed,
                    RestorationMethod = "PnPUtil",
                    TargetWindowsPath = @"C:\Windows",
                    ApiResultText = "Driver package added and installed."
                },
                new DriverPackageRestorationResult
                {
                    PackageId = "pkg-arm",
                    OriginalInf = "qcwlan.inf",
                    Status = DriverPackageRestorationStatus.Skipped,
                    RestorationMethod = "PnPUtil",
                    TargetWindowsPath = @"C:\Windows",
                    ErrorDetails = "Incompatible architecture."
                }
            ]
        });

        var vm2 = CreateViewModel(
            detectionService: detectionService,
            restorationService: restorationService,
            confirmationService: acceptedConfirmation);

        await vm2.RefreshDetectionAsync();
        vm2.RestoreBackupPath = @"D:\DriverBackups\ThinkPad_X1";
        await vm2.LoadBackupAsync();
        await vm2.RestoreAllAsync();

        Assert.Equal(1, acceptedConfirmation.RestorePromptCount);
        Assert.Equal(1, restorationService.RestoreCallCount);
        Assert.Equal(1, vm2.RestorationInstalledCount);
        Assert.Equal(1, vm2.RestorationSkippedCount);
        Assert.Equal(DriverPackageRestorationStatus.Installed, vm2.AllBackupPackages[0].RestorationStatus);
        Assert.Equal(DriverPackageRestorationStatus.Skipped, vm2.AllBackupPackages[1].RestorationStatus);
    }

    [Fact]
    public async Task CancelDetectionAndScan_WhileInFlight_CancelsCleanlyWithoutObjectDisposedException()
    {
        var scanStarted = new TaskCompletionSource();
        var scanningService = new StubDriverScanningService
        {
            ScanHandler = async (target, _, ct) =>
            {
                scanStarted.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return new DriverScanResult { TargetWindowsPath = target.SystemInfo.WindowsDirectory };
            }
        };

        var detectionService = new StubWindowsDetectionService
        {
            AllResult = new WindowsDetectionResult
            {
                CurrentInstallation = new WindowsInstallation
                {
                    Id = "online-win11",
                    IsCurrentWindows = true,
                    Confidence = WindowsDetectionConfidence.ValidInstallation,
                    SystemInfo = new WindowsSystemInformation
                    {
                        ProductName = "Windows 11 Pro",
                        Architecture = "x64",
                        WindowsDirectory = @"C:\Windows",
                        SystemDirectory = @"C:\Windows\System32",
                        InstallationPath = @"C:\Windows"
                    }
                }
            }
        };

        var vm = CreateViewModel(detectionService: detectionService, scanningService: scanningService);
        await vm.RefreshDetectionAsync();

        var scanTask = vm.StartScanAsync();
        await scanStarted.Task;

        vm.StopScanCommand.Execute(null);
        await scanTask;

        Assert.False(vm.IsScanning);
        Assert.Equal("Scan Cancelled", vm.ScanStatusText);
    }
}
