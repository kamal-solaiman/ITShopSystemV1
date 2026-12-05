using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure.Drivers;
using ITShopSystemV1.Infrastructure.Windows;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class MachineModelResolverTests
{
    private sealed class StubOfflineRegistryReader(OfflineMachineIdentityResult result) : IOfflineRegistryReader
    {
        public int MachineIdentityCalls { get; private set; }
        public string LastSystemHivePath { get; private set; } = string.Empty;

        public OfflineWindowsRegistryMetadata ReadSoftwareCurrentVersion(
            string softwareHivePath,
            CancellationToken cancellationToken = default) =>
            new() { HiveParsed = false };

        public OfflineDriverDatabaseResult ReadSystemDriverInfMappings(
            string systemHivePath,
            CancellationToken cancellationToken = default) =>
            new() { HiveParsed = false };

        public OfflineMachineIdentityResult ReadSystemMachineIdentity(
            string systemHivePath,
            CancellationToken cancellationToken = default)
        {
            MachineIdentityCalls++;
            LastSystemHivePath = systemHivePath;
            return result;
        }
    }

    [Fact]
    public void ResolveComputerModelFolderName_OfflineTarget_ReadsOfflineSystemHiveOnly()
    {
        var offlineReader = new StubOfflineRegistryReader(new OfflineMachineIdentityResult
        {
            HiveParsed = true,
            SystemManufacturer = "Lenovo",
            SystemProductName = "ThinkPad T14 Gen 3",
            ComputerName = "OFFICE-PC"
        });

        var resolver = new MachineModelResolver(offlineReader);
        var target = new WindowsInstallation
        {
            Id = "offline-d",
            IsCurrentWindows = false,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            SystemInfo = new WindowsSystemInformation { WindowsDirectory = @"D:\Windows" }
        };

        var folder = resolver.ResolveComputerModelFolderName(target);

        Assert.Equal(1, offlineReader.MachineIdentityCalls);
        Assert.Equal(System.IO.Path.Combine(@"D:\Windows", "System32", "Config", "SYSTEM"), offlineReader.LastSystemHivePath);
        Assert.Equal("Lenovo_ThinkPad_T14_Gen_3", folder);
    }

    [Fact]
    public void ResolveComputerModelFolderName_OfflineTargetWithPlaceholderModel_FallsBackToBaseBoardOrComputerName()
    {
        var offlineReader = new StubOfflineRegistryReader(new OfflineMachineIdentityResult
        {
            HiveParsed = true,
            SystemManufacturer = "To be filled by O.E.M.",
            SystemProductName = "System Product Name",
            BaseBoardManufacturer = "Default string",
            BaseBoardProduct = "Not Applicable",
            ComputerName = "REPAIR-BENCH-04"
        });

        var resolver = new MachineModelResolver(offlineReader);
        var target = new WindowsInstallation
        {
            Id = "offline-e",
            IsCurrentWindows = false,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            SystemInfo = new WindowsSystemInformation { WindowsDirectory = @"E:\Windows" }
        };

        var folder = resolver.ResolveComputerModelFolderName(target);

        Assert.Equal("REPAIR-BENCH-04", folder);
    }

    [Fact]
    public void ResolveComputerModelFolderName_OfflineTargetWithValidBaseBoard_UsesBaseBoardWhenSystemModelMissing()
    {
        var offlineReader = new StubOfflineRegistryReader(new OfflineMachineIdentityResult
        {
            HiveParsed = true,
            SystemManufacturer = "System Manufacturer",
            SystemProductName = "System Product Name",
            BaseBoardManufacturer = "ASUSTeK COMPUTER INC.",
            BaseBoardProduct = "ROG STRIX B550-F GAMING",
            ComputerName = "WORKSTATION-01"
        });

        var resolver = new MachineModelResolver(offlineReader);
        var target = new WindowsInstallation
        {
            Id = "offline-b",
            IsCurrentWindows = false,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            SystemInfo = new WindowsSystemInformation { WindowsDirectory = @"E:\Windows" }
        };

        var folder = resolver.ResolveComputerModelFolderName(target);

        Assert.Equal("ASUSTeK_COMPUTER_INC._ROG_STRIX_B550-F_GAMING", folder);
    }

    [Fact]
    public void ResolveComputerModelFolderName_OfflineTargetWithoutAnyIdentity_UsesOfflineWindowsFallbackWithoutFabrication()
    {
        var offlineReader = new StubOfflineRegistryReader(new OfflineMachineIdentityResult
        {
            HiveParsed = false,
            ErrorMessage = "Hive missing"
        });

        var resolver = new MachineModelResolver(offlineReader);
        var target = new WindowsInstallation
        {
            Id = "offline-f",
            IsCurrentWindows = false,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            SystemInfo = new WindowsSystemInformation { WindowsDirectory = @"F:\Windows" }
        };

        var folder = resolver.ResolveComputerModelFolderName(target);

        Assert.Equal("Offline_Windows", folder);
    }

    [Fact]
    public void ResolveComputerModelFolderName_OnlineTarget_NeverReadsOfflineHive()
    {
        var offlineReader = new StubOfflineRegistryReader(new OfflineMachineIdentityResult
        {
            HiveParsed = true,
            SystemManufacturer = "ShouldNotBeRead",
            SystemProductName = "ShouldNotBeRead"
        });

        var resolver = new MachineModelResolver(offlineReader);
        var target = new WindowsInstallation
        {
            Id = "online-c",
            IsCurrentWindows = true,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            SystemInfo = new WindowsSystemInformation { WindowsDirectory = @"C:\Windows" }
        };

        var folder = resolver.ResolveComputerModelFolderName(target);

        Assert.Equal(0, offlineReader.MachineIdentityCalls);
        Assert.False(string.IsNullOrWhiteSpace(folder));
    }

    [Fact]
    public void ResolveComputerModelFolderName_OverrideModel_SanitizesInvalidCharsAndReservedNames()
    {
        var offlineReader = new StubOfflineRegistryReader(new OfflineMachineIdentityResult { HiveParsed = false });
        var resolver = new MachineModelResolver(offlineReader);
        var target = new WindowsInstallation
        {
            Id = "offline-override",
            IsCurrentWindows = false,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            SystemInfo = new WindowsSystemInformation { WindowsDirectory = @"D:\Windows" }
        };

        Assert.Equal("Dell_Latitude_5430", resolver.ResolveComputerModelFolderName(target, "Dell Latitude 5430"));
        Assert.Equal("ASUS_ROG_Zephyrus_G14", resolver.ResolveComputerModelFolderName(target, "ASUS ROG: Zephyrus/G14"));
        Assert.Equal("_CON", resolver.ResolveComputerModelFolderName(target, "CON"));
    }
}
