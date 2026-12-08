using System.Collections.ObjectModel;
using ITShopSystemV1.App.ViewModels;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using Xunit;

namespace ITShopSystemV1.Core.Tests;

public sealed class HomeViewModelTests
{
    private sealed class NullLogger : IAppLogger
    {
        public void Debug(string messageTemplate, params object?[] propertyValues) { }
        public void Information(string messageTemplate, params object?[] propertyValues) { }
        public void Warning(string messageTemplate, params object?[] propertyValues) { }
        public void Error(string messageTemplate, params object?[] propertyValues) { }
        public void Error(Exception? exception, string messageTemplate, params object?[] propertyValues) { }
        public void Fatal(Exception? exception, string messageTemplate, params object?[] propertyValues) { }
    }

    private sealed class StubModuleCatalog : IModuleCatalog
    {
        public IReadOnlyList<ModuleDescriptor> Modules { get; } = Array.Empty<ModuleDescriptor>();
    }

    private sealed class StubEnvironmentService(bool isElevated = true) : IEnvironmentInfoService
    {
        public EnvironmentInfo GetCurrentEnvironment() => new()
        {
            Mode = RuntimeEnvironmentMode.StandardWindows,
            OperatingSystemDescription = "Microsoft Windows 11 Pro",
            Architecture = "X64",
            IsElevated = isElevated,
            DotNetVersion = ".NET 10.0.0",
            ApplicationVersion = "1.0.0",
            LogDirectory = "C:\\Logs",
            MachineName = "WORKBENCH-01"
        };
    }

    private sealed class StubHardwareService(SystemHardwareInfo info) : ISystemHardwareInfoService
    {
        public SystemHardwareInfo GetSystemHardwareInfo() => info;
        public Task<SystemHardwareInfo> GetSystemHardwareInfoAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(info);
    }

    private sealed class StubStorageService(StorageDiscoveryResult result) : IStorageDiscoveryService
    {
        public Task<StorageDiscoveryResult> DiscoverStorageAsync(
            IProgress<WindowsDetectionProgress>? progress = null,
            CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private sealed class StubNavigationService : INavigationService
    {
        public object? CurrentView => null;
        public object? CurrentViewModel => null;
        public string? CurrentRouteKey => "home";
        public bool CanGoBack => false;
        public ObservableCollection<NavigationItem> NavigationItems { get; } = [];
        public event EventHandler<NavigationEventArgs>? Navigated;
        public Task<bool> NavigateToAsync(string routeKey, object? parameter = null, CancellationToken cancellationToken = default)
        {
            Navigated?.Invoke(this, new NavigationEventArgs { RouteKey = routeKey, ViewModel = new object() });
            return Task.FromResult(true);
        }
        public Task<bool> GoBackAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class StubWindowService : IWindowService
    {
        public int OpenSecondaryWindowCount => 0;
        public Task<bool> OpenModuleWindowAsync(string routeKey, object? parameter = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
        public void CloseAllSecondaryWindows() { }
    }

    [Fact]
    public async Task RefreshCommand_PopulatesHardwareDisksPartitionsBitLockerAlerts_AndKeepsEncryptedPartitionsVisibleWhenFiltering()
    {
        var hw = new SystemHardwareInfo
        {
            Manufacturer = "Dell Inc.",
            Model = "Latitude 5420",
            BiosVersion = "1.28.0",
            BiosReleaseDate = "04/15/2025",
            SerialNumber = "H123456",
            SerialNumberLabel = "Service Tag (S/N)",
            ExpressServiceCode = "370-692-704-58",
            VendorProfileName = "Dell",
            BootMode = FirmwareBootMode.Uefi,
            SecureBootEnabled = true,
            TotalPhysicalMemoryBytes = 16L * 1024 * 1024 * 1024,
            AvailablePhysicalMemoryBytes = 8L * 1024 * 1024 * 1024
        };

        var efi = new StoragePartition
        {
            Id = "d0-p1",
            DiskNumber = 0,
            PartitionNumber = 1,
            PartitionStyle = PartitionTableStyle.Gpt,
            PartitionTypeName = "EFI System (ESP)",
            FileSystem = "FAT32",
            TotalSizeBytes = 260L * 1024 * 1024,
            IsSystemOrReserved = true,
            IsAccessible = false,
            BitLocker = new BitLockerVolumeInfo { Status = BitLockerStatus.NotApplicable }
        };

        var osPart = new StoragePartition
        {
            Id = "d0-p2",
            DiskNumber = 0,
            PartitionNumber = 2,
            DriveLetter = "C:",
            RootPath = "C:\\",
            VolumeLabel = "Windows",
            FileSystem = "NTFS",
            PartitionStyle = PartitionTableStyle.Gpt,
            PartitionTypeName = "Basic Data",
            TotalSizeBytes = 500L * 1024 * 1024 * 1024,
            FreeSpaceBytes = 200L * 1024 * 1024 * 1024,
            IsAccessible = true,
            BitLocker = new BitLockerVolumeInfo
            {
                Status = BitLockerStatus.Protected,
                EncryptionMethod = "XTS-AES 128",
                EncryptionPercentage = 100.0,
                KeyProtectors = ["TPM", "Numerical Password"]
            }
        };

        var lockedUnlettered = new StoragePartition
        {
            Id = "d0-p3",
            DiskNumber = 0,
            PartitionNumber = 3,
            PartitionStyle = PartitionTableStyle.Gpt,
            PartitionTypeName = "Basic Data",
            TotalSizeBytes = 400L * 1024 * 1024 * 1024,
            IsAccessible = false,
            BitLocker = new BitLockerVolumeInfo { Status = BitLockerStatus.Locked }
        };

        var ramDisk = new StoragePartition
        {
            Id = "orphan-x",
            DriveLetter = "X:",
            RootPath = "X:\\",
            VolumeLabel = "Boot",
            FileSystem = "NTFS",
            TotalSizeBytes = 512L * 1024 * 1024,
            FreeSpaceBytes = 400L * 1024 * 1024,
            IsAccessible = true,
            BitLocker = new BitLockerVolumeInfo { Status = BitLockerStatus.Off }
        };

        var disk0 = new StorageDisk
        {
            DiskNumber = 0,
            Model = "Samsung PM9A1 NVMe 1TB",
            SerialNumber = "S677NX0R123456",
            FirmwareRevision = "GXA7401Q",
            BusType = StorageBusType.Nvme,
            MediaType = StorageMediaType.NvmeSsd,
            PartitionStyle = PartitionTableStyle.Gpt,
            TotalSizeBytes = 1000L * 1024 * 1024 * 1024,
            SmartPredictFailure = true,
            TemperatureCelsius = 44,
            IsAccessible = true,
            Partitions = [efi, osPart, lockedUnlettered]
        };

        var storageResult = new StorageDiscoveryResult
        {
            Disks = [disk0],
            Partitions = [efi, osPart, lockedUnlettered, ramDisk]
        };

        var vm = new HomeViewModel(
            new StubModuleCatalog(),
            new StubEnvironmentService(isElevated: true),
            new StubHardwareService(hw),
            new StubStorageService(storageResult),
            new StubNavigationService(),
            new StubWindowService(),
            new NullLogger());

        // Hardware is immediately available in constructor.
        Assert.Equal("Dell Inc.", vm.HardwareInfo.DisplayManufacturer);
        Assert.Equal("Latitude 5420", vm.HardwareInfo.DisplayModel);
        Assert.Equal("1.28.0", vm.HardwareInfo.DisplayBiosVersion);
        Assert.Contains("370-692-704-58", vm.SerialSubtext);

        await vm.RefreshCommand.ExecuteAsync();

        Assert.True(vm.HasCompletedStorageScan);
        Assert.False(vm.IsLoadingStorage);
        Assert.Single(vm.Disks);
        Assert.Single(vm.OrphanPartitions);
        Assert.Equal(3, vm.Disks[0].VisiblePartitions.Count);

        // BitLocker KPI reflects Locked priority and alert banner is active.
        Assert.Equal(BitLockerStatus.Locked, vm.OverallBitLockerStatus);
        Assert.Equal("1 Locked", vm.BitLockerSummaryTitle);
        Assert.True(vm.HasBitLockerAlert);
        Assert.True(vm.HasSmartAlert);

        // Hiding system/unmounted partitions hides EFI, but KEEPS unlettered Locked BitLocker partition visible.
        vm.ShowSystemPartitions = false;
        Assert.Equal(2, vm.Disks[0].VisiblePartitions.Count);
        Assert.Contains(vm.Disks[0].VisiblePartitions, p => p.Id == "d0-p2");
        Assert.Contains(vm.Disks[0].VisiblePartitions, p => p.Id == "d0-p3");
        Assert.DoesNotContain(vm.Disks[0].VisiblePartitions, p => p.Id == "d0-p1");

        // Expand / collapse commands
        vm.CollapseAllDisksCommand.Execute(null);
        Assert.False(vm.Disks[0].IsExpanded);
        vm.ExpandAllDisksCommand.Execute(null);
        Assert.True(vm.Disks[0].IsExpanded);

        // Full diagnostic clipboard report includes key details
        var report = vm.BuildFullDiagnosticReport();
        Assert.Contains("Dell Inc.", report);
        Assert.Contains("Latitude 5420", report);
        Assert.Contains("1.28.0", report);
        Assert.Contains("H123456", report);
        Assert.Contains("370-692-704-58", report);
        Assert.Contains("Samsung PM9A1 NVMe 1TB", report);
        Assert.Contains("BitLocker: Protected", report);
        Assert.Contains("BitLocker: Locked", report);
    }

    [Fact]
    public async Task RefreshCommand_ShowsNoBitLocker_WhenAllDataVolumesAreOff()
    {
        var part = new StoragePartition
        {
            Id = "d0-p1",
            DiskNumber = 0,
            PartitionNumber = 1,
            DriveLetter = "C:",
            RootPath = "C:\\",
            FileSystem = "NTFS",
            TotalSizeBytes = 256L * 1024 * 1024 * 1024,
            FreeSpaceBytes = 128L * 1024 * 1024 * 1024,
            IsAccessible = true,
            BitLocker = new BitLockerVolumeInfo { Status = BitLockerStatus.Off }
        };

        var disk = new StorageDisk
        {
            DiskNumber = 0,
            Model = "WD Blue SATA SSD",
            BusType = StorageBusType.Sata,
            MediaType = StorageMediaType.Ssd,
            TotalSizeBytes = 256L * 1024 * 1024 * 1024,
            SmartPredictFailure = false,
            IsAccessible = true,
            Partitions = [part]
        };

        var vm = new HomeViewModel(
            new StubModuleCatalog(),
            new StubEnvironmentService(),
            new StubHardwareService(new SystemHardwareInfo()),
            new StubStorageService(new StorageDiscoveryResult { Disks = [disk], Partitions = [part] }),
            new StubNavigationService(),
            new StubWindowService(),
            new NullLogger());

        await vm.RefreshCommand.ExecuteAsync();

        Assert.Equal(BitLockerStatus.Off, vm.OverallBitLockerStatus);
        Assert.Equal("No BitLocker", vm.BitLockerSummaryTitle);
        Assert.False(vm.HasBitLockerAlert);
        Assert.False(vm.HasSmartAlert);
    }

    [Fact]
    public void ViewMode_DefaultsToCompactSummary_AndTogglesCleanly()
    {
        var hw = new SystemHardwareInfo
        {
            Manufacturer = "HP",
            Model = "ProBook 450 G8",
            BootMode = FirmwareBootMode.Uefi,
            SecureBootEnabled = false,
            BiosVersion = "T70 Ver. 01.12.00",
            SerialNumber = "5CD1234ABC",
            TotalPhysicalMemoryBytes = 16L * 1024 * 1024 * 1024,
            AvailablePhysicalMemoryBytes = 8L * 1024 * 1024 * 1024
        };

        var vm = new HomeViewModel(
            new StubModuleCatalog(),
            new StubEnvironmentService(),
            new StubHardwareService(hw),
            new StubStorageService(new StorageDiscoveryResult()),
            new StubNavigationService(),
            new StubWindowService(),
            new NullLogger());

        // Opens on compact summary view by default
        Assert.True(vm.IsSummaryView);
        Assert.False(vm.IsDetailedView);
        Assert.True(vm.IsSecureBootDisabled);
        Assert.False(vm.IsSecureBootEnabled);
        Assert.True(vm.HasCompactRamFreeHint);
        Assert.Contains("8", vm.CompactRamFreeHint);
        Assert.Contains("BIOS T70 Ver. 01.12.00", vm.CompactBiosFooterText);
        Assert.Contains("S/N 5CD1234ABC", vm.CompactBiosFooterText);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.ShowDetailedViewCommand.Execute(null);
        Assert.True(vm.IsDetailedView);
        Assert.False(vm.IsSummaryView);
        Assert.Contains(nameof(HomeViewModel.IsDetailedView), changed);
        Assert.Contains(nameof(HomeViewModel.IsSummaryView), changed);

        vm.ShowSummaryViewCommand.Execute(null);
        Assert.False(vm.IsDetailedView);
        Assert.True(vm.IsSummaryView);

        vm.ToggleViewModeCommand.Execute(null);
        Assert.True(vm.IsDetailedView);

        vm.IsSummaryView = true;
        Assert.False(vm.IsDetailedView);
        Assert.True(vm.IsSummaryView);
    }

    [Fact]
    public async Task RefreshCommand_PopulatesCompactDiskBreakdown_AndPerDiskSummaryRows()
    {
        var efi = new StoragePartition
        {
            Id = "d0-p1",
            DiskNumber = 0,
            PartitionNumber = 1,
            FileSystem = "FAT32",
            TotalSizeBytes = 100L * 1024 * 1024,
            IsSystemOrReserved = true,
            BitLocker = new BitLockerVolumeInfo { Status = BitLockerStatus.NotApplicable }
        };
        var partC = new StoragePartition
        {
            Id = "d0-p2",
            DiskNumber = 0,
            PartitionNumber = 2,
            DriveLetter = "C:",
            RootPath = "C:\\",
            FileSystem = "NTFS",
            TotalSizeBytes = 200L * 1024 * 1024 * 1024,
            FreeSpaceBytes = 100L * 1024 * 1024 * 1024,
            IsAccessible = true,
            BitLocker = new BitLockerVolumeInfo { Status = BitLockerStatus.Off }
        };
        var partD = new StoragePartition
        {
            Id = "d0-p3",
            DiskNumber = 0,
            PartitionNumber = 3,
            DriveLetter = "D:",
            RootPath = "D:\\",
            FileSystem = "NTFS",
            TotalSizeBytes = 300L * 1024 * 1024 * 1024,
            FreeSpaceBytes = 150L * 1024 * 1024 * 1024,
            IsAccessible = true,
            BitLocker = new BitLockerVolumeInfo { Status = BitLockerStatus.Off }
        };
        var partE = new StoragePartition
        {
            Id = "d0-p4",
            DiskNumber = 0,
            PartitionNumber = 4,
            DriveLetter = "E:",
            RootPath = "E:\\",
            FileSystem = "exFAT",
            TotalSizeBytes = 400L * 1024 * 1024 * 1024,
            FreeSpaceBytes = 200L * 1024 * 1024 * 1024,
            IsAccessible = true,
            BitLocker = new BitLockerVolumeInfo { Status = BitLockerStatus.Off }
        };

        var hdd = new StorageDisk
        {
            DiskNumber = 0,
            Model = "Seagate Barracuda 1TB",
            BusType = StorageBusType.Sata,
            MediaType = StorageMediaType.Hdd,
            PartitionStyle = PartitionTableStyle.Gpt,
            TotalSizeBytes = 1000L * 1024 * 1024 * 1024,
            IsAccessible = true,
            Partitions = [efi, partC, partD, partE]
        };

        var nvmePart = new StoragePartition
        {
            Id = "d1-p1",
            DiskNumber = 1,
            PartitionNumber = 1,
            DriveLetter = "F:",
            RootPath = "F:\\",
            FileSystem = "NTFS",
            TotalSizeBytes = 512L * 1024 * 1024 * 1024,
            IsAccessible = true,
            BitLocker = new BitLockerVolumeInfo { Status = BitLockerStatus.Protected }
        };
        var nvme = new StorageDisk
        {
            DiskNumber = 1,
            Model = "Samsung 980 PRO 512GB",
            BusType = StorageBusType.Nvme,
            MediaType = StorageMediaType.NvmeSsd,
            PartitionStyle = PartitionTableStyle.Gpt,
            TotalSizeBytes = 512L * 1024 * 1024 * 1024,
            IsAccessible = true,
            Partitions = [nvmePart]
        };

        var usbPart = new StoragePartition
        {
            Id = "d2-p1",
            DiskNumber = 2,
            PartitionNumber = 1,
            DriveLetter = "G:",
            RootPath = "G:\\",
            FileSystem = "FAT32",
            TotalSizeBytes = 32L * 1024 * 1024 * 1024,
            IsAccessible = true,
            BitLocker = new BitLockerVolumeInfo { Status = BitLockerStatus.Unknown }
        };
        var usb = new StorageDisk
        {
            DiskNumber = 2,
            Model = "SanDisk Ultra USB",
            BusType = StorageBusType.Usb,
            MediaType = StorageMediaType.Removable,
            PartitionStyle = PartitionTableStyle.Mbr,
            TotalSizeBytes = 32L * 1024 * 1024 * 1024,
            IsRemovable = true,
            IsAccessible = true,
            Partitions = [usbPart]
        };

        var vm = new HomeViewModel(
            new StubModuleCatalog(),
            new StubEnvironmentService(),
            new StubHardwareService(new SystemHardwareInfo()),
            new StubStorageService(new StorageDiscoveryResult
            {
                Disks = [hdd, nvme, usb],
                Partitions = [efi, partC, partD, partE, nvmePart, usbPart]
            }),
            new StubNavigationService(),
            new StubWindowService(),
            new NullLogger());

        await vm.RefreshCommand.ExecuteAsync();

        Assert.Equal("3 disks : 1 HDD, 0 SSD, 1 NVMe, 1 Removable", vm.CompactPhysicalDisksSummary);
        Assert.True(vm.HasCompactFreeSpaceHint);
        Assert.False(vm.ShowCompactDiskPlaceholder);

        // Disk 0: SATA HDD with EFI FAT32 + C/D NTFS + E exFAT -> ignores unlettered EFI in compact FS pill
        var row0 = vm.Disks[0];
        Assert.Equal("Disk 0", row0.CompactDiskLabel);
        Assert.Equal("HDD", row0.CompactMediaTypeText);
        Assert.True(row0.ShowCompactBusBadge);
        Assert.Equal("SATA", row0.BusTypeText);
        Assert.True(row0.ShowCompactPartitionStyleBadge);
        Assert.Equal("GPT", row0.PartitionStyleText);
        Assert.Equal("NTFS/EXFAT", row0.CompactFileSystemText);
        Assert.Equal(BitLockerStatus.Off, row0.CompactBitLockerStatus);
        Assert.Equal("BitLocker: Off", row0.CompactBitLockerText);
        Assert.Equal("C / D / E", row0.CompactPartitionsText);
        Assert.Equal("(+1 sys)", row0.CompactExtraPartitionsText);

        // Disk 1: NVMe SSD suppresses duplicate "NVMe" bus badge
        var row1 = vm.Disks[1];
        Assert.Equal("NVMe", row1.CompactMediaTypeText);
        Assert.False(row1.ShowCompactBusBadge);
        Assert.Equal("NTFS", row1.CompactFileSystemText);
        Assert.Equal(BitLockerStatus.Protected, row1.CompactBitLockerStatus);
        Assert.Equal("BitLocker: On", row1.CompactBitLockerText);
        Assert.Equal("F", row1.CompactPartitionsText);
        Assert.False(row1.HasCompactExtraPartitions);

        // Disk 2: USB Removable with Unknown BitLocker shows '?'
        var row2 = vm.Disks[2];
        Assert.Equal("Removable", row2.CompactMediaTypeText);
        Assert.True(row2.ShowCompactBusBadge);
        Assert.Equal("USB", row2.BusTypeText);
        Assert.Equal("MBR", row2.PartitionStyleText);
        Assert.Equal(BitLockerStatus.Unknown, row2.CompactBitLockerStatus);
        Assert.Equal("BitLocker: ?", row2.CompactBitLockerText);
    }

    [Fact]
    public async Task RefreshCommand_HidesEmptyDiskPlaceholder_WhenOnlyOrphanVolumeExists()
    {
        var winPeX = new StoragePartition
        {
            Id = "winpe-x",
            DiskNumber = null,
            DriveLetter = "X:",
            RootPath = "X:\\",
            FileSystem = "NTFS",
            TotalSizeBytes = 512L * 1024 * 1024,
            IsAccessible = true,
            BitLocker = new BitLockerVolumeInfo { Status = BitLockerStatus.NotApplicable }
        };

        var vm = new HomeViewModel(
            new StubModuleCatalog(),
            new StubEnvironmentService(),
            new StubHardwareService(new SystemHardwareInfo()),
            new StubStorageService(new StorageDiscoveryResult
            {
                Disks = [],
                Partitions = [winPeX]
            }),
            new StubNavigationService(),
            new StubWindowService(),
            new NullLogger());

        await vm.RefreshCommand.ExecuteAsync();

        Assert.Equal("0 disks : 0 HDD, 0 SSD, 0 NVMe", vm.CompactPhysicalDisksSummary);
        Assert.True(vm.HasCompactOrphanSummary);
        Assert.Contains("X:", vm.CompactOrphanSummaryText);
        Assert.False(vm.ShowCompactDiskPlaceholder);
    }
}
