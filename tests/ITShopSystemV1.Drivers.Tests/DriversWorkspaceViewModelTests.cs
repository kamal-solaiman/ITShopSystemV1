using System.IO;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Modules.Drivers.Interfaces;
using ITShopSystemV1.Modules.Drivers.Models;
using ITShopSystemV1.Modules.Drivers.Services;
using ITShopSystemV1.Modules.Drivers.ViewModels;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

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
        public string? LastOpenedPath { get; private set; }

        public bool TryOpenFolder(string folderPath, out string? errorMessage)
        {
            LastOpenedPath = folderPath;
            errorMessage = succeed ? null : "Folder does not exist.";
            return succeed;
        }
    }

    private static DriversWorkspaceViewModel CreateViewModel(
        string? pickedFolder = null,
        bool openFolderSucceeds = true)
    {
        return new DriversWorkspaceViewModel(
            new NullAppLogger(),
            new StubEnvironmentInfoService(),
            new StubFolderPickerService(pickedFolder),
            new StubFolderLauncherService(openFolderSucceeds),
            new DriverPreviewDataProvider());
    }

    [Fact]
    public void InitialState_LoadsPreviewRows_AndDisablesPendingEngineCommands()
    {
        var vm = CreateViewModel();

        Assert.True(vm.IsPreviewDataLoaded);
        Assert.Equal(5, vm.TotalDriversCount);
        Assert.Equal(5, vm.FilteredDriversCount);
        Assert.False(vm.StartScanCommand.CanExecute(null));
        Assert.False(vm.StopScanCommand.CanExecute(null));
        Assert.False(vm.ExtractAllCommand.CanExecute(null));
        Assert.False(vm.ExtractSelectedCommand.CanExecute(null));
        Assert.True(vm.SelectAllCommand.CanExecute(null));
    }

    [Fact]
    public void SearchAndFilters_NarrowAndResetPreviewRows()
    {
        var vm = CreateViewModel();

        vm.SearchText = "Realtek";
        Assert.Single(vm.FilteredDrivers);
        Assert.Equal("oem18.inf", vm.FilteredDrivers[0].InfName);

        vm.ClearFiltersCommand.Execute(null);
        Assert.Equal(5, vm.FilteredDriversCount);

        vm.SelectedCategory = DriverCategory.Display;
        Assert.Single(vm.FilteredDrivers);
        Assert.Equal("Intel Corporation", vm.FilteredDrivers[0].Manufacturer);

        vm.ClearFiltersCommand.Execute(null);
        vm.SelectedArchitecture = "ARM64";
        Assert.Single(vm.FilteredDrivers);
        Assert.Equal("Qualcomm", vm.FilteredDrivers[0].Manufacturer);

        vm.ClearFiltersCommand.Execute(null);
        vm.SelectedManufacturer = "Intel Corporation";
        Assert.Equal(2, vm.FilteredDriversCount);
    }

    [Fact]
    public void RowSelection_UpdatesSelectedCount_AndHeaderToggleState()
    {
        var vm = CreateViewModel();

        vm.SelectAllCommand.Execute(null);
        Assert.Equal(5, vm.SelectedDriversCount);
        Assert.True(vm.IsAllFilteredSelected);

        vm.FilteredDrivers[0].IsSelected = false;
        Assert.Equal(4, vm.SelectedDriversCount);
        Assert.False(vm.IsAllFilteredSelected);

        vm.DeselectAllCommand.Execute(null);
        Assert.Equal(0, vm.SelectedDriversCount);
        Assert.False(vm.IsAllFilteredSelected);
    }

    [Fact]
    public void BrowseWindowsPath_UpdatesTargetInfo_AndSwitchesToOfflineMode()
    {
        var vm = CreateViewModel(pickedFolder: @"D:\Windows");

        vm.BrowseWindowsPathCommand.Execute(null);

        Assert.Equal(DriverScanMode.OfflineWindows, vm.SelectedScanMode);
        Assert.Equal(@"D:\Windows", vm.ManualWindowsPath);
        Assert.Equal(@"D:\Windows", vm.SelectedWindowsPath);
        Assert.Equal("D:", vm.SelectedWindowsPartition);
    }

    [Fact]
    public void ToggleDetails_AndPreviewClearReload_WorkCleanly()
    {
        var vm = CreateViewModel();

        Assert.True(vm.IsDetailsVisible);
        vm.ToggleDetailsCommand.Execute(null);
        Assert.False(vm.IsDetailsVisible);

        vm.ClearPreviewDataCommand.Execute(null);
        Assert.False(vm.IsPreviewDataLoaded);
        Assert.Equal(0, vm.TotalDriversCount);
        Assert.Equal(0, vm.FilteredDriversCount);

        vm.LoadPreviewDataCommand.Execute(null);
        Assert.True(vm.IsPreviewDataLoaded);
        Assert.Equal(5, vm.TotalDriversCount);
    }

    [Fact]
    public void CollapsiblePanels_ToggleStatisticsAndFilters_WorkCleanly()
    {
        var vm = CreateViewModel();

        Assert.True(vm.IsStatisticsExpanded);
        Assert.True(vm.IsFiltersExpanded);

        vm.ToggleStatisticsCommand.Execute(null);
        vm.ToggleFiltersCommand.Execute(null);

        Assert.False(vm.IsStatisticsExpanded);
        Assert.False(vm.IsFiltersExpanded);

        vm.IsStatisticsExpanded = true;
        vm.IsFiltersExpanded = true;

        Assert.True(vm.IsStatisticsExpanded);
        Assert.True(vm.IsFiltersExpanded);
    }
}
