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
/// UI-only ViewModel tests for DriversWorkspaceViewModel using explicit test fixtures.
/// These tests do NOT exercise live Windows/DriverStore scanning or extraction engines.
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

    private sealed class StubFolderPickerService(string? folderToReturn) : IFolderPickerService
    {
        public string? PickFolder(string title, string? initialDirectory = null) => folderToReturn;
    }

    private sealed class StubFolderLauncherService(bool succeed) : IFolderLauncherService
    {
        public bool TryOpenFolder(string folderPath, out string? errorMessage)
        {
            errorMessage = succeed ? null : "Folder does not exist.";
            return succeed;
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

    private static DriversWorkspaceViewModel CreateViewModel(
        string? pickedFolder = null,
        bool openFolderSucceeds = true,
        string? saveLogPath = null,
        StubClipboardService? clipboard = null)
    {
        return new DriversWorkspaceViewModel(
            new NullAppLogger(),
            new StubEnvironmentInfoService(),
            new StubFolderPickerService(pickedFolder),
            new StubFolderLauncherService(openFolderSucceeds),
            new StubSaveFilePickerService(saveLogPath),
            clipboard ?? new StubClipboardService());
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
    public void SearchAndFilters_SupportNameInfHardwareIdAndFacets()
    {
        var vm = CreateViewModel();
        vm.LoadPackages(CreateExplicitUiTestPackages());

        Assert.Equal(3, vm.TotalDriversCount);
        Assert.Equal(3, vm.FilteredDriversCount);
        Assert.True(vm.IsSourceFilterEnabled);

        // Search by Hardware ID
        vm.SearchText = "VEN_10EC";
        Assert.Single(vm.FilteredDrivers);
        Assert.Equal("oem18.inf", vm.FilteredDrivers[0].InfName);

        // Search by INF Name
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

        // Clicking active stat card again resets back to All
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
    public void ExtractionOptions_AndBrowseWindows_UpdateStateAndActivityLog()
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

            vm.BrowseWindowsPathCommand.Execute(null);
            Assert.True(vm.IsOfflineModeSelected);
            Assert.Equal(@"D:\Windows", vm.SelectedWindowsPath);
            Assert.Equal("D:", vm.SelectedWindowsPartition);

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
}
