using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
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

        public OfflineWindowsRegistryInfo ReadSoftwareHiveInfo(string windowsDirectory) =>
            new(false, null, null, null, null, null);

        public IReadOnlyDictionary<string, string> ReadInstalledInfPublishedMap(string windowsDirectory) =>
            new Dictionary<string, string>();

        public OfflineMachineIdentityResult ReadSystemMachineIdentity(string windowsDirectory)
        {
            MachineIdentityCalls++;
            return result;
        }
    }

    private sealed class RecordingOnlineReader(string? manufacturer, string? model) : ICurrentWindowsRegistryReader
    {
        public int BiosReadCalls { get; private set; }

        public CurrentWindowsRegistryInfo ReadInstalledWindowsInfo() =>
            new(true, null, null, null, null, null);

        public (string? Manufacturer, string? Model) ReadCurrentMachineBiosIdentity()
        {
            BiosReadCalls++;
            return (manufacturer, model);
        }
    }

    [Fact]
    public void Resolve_OfflineTarget_NeverReadsCurrentHostBios_AndUsesOfflineIdentity()
    {
        var onlineReader = new RecordingOnlineReader("HostManufacturer", "HostModel");
        var offlineReader = new StubOfflineRegistryReader(
            new OfflineMachineIdentityResult(true, "Lenovo", "ThinkPad T14 Gen 3", null, "OFFICE-PC", null));

        var resolver = new MachineModelResolver(onlineReader, offlineReader);
        var target = new WindowsInstallation
        {
            Id = "offline-d",
            IsCurrentWindows = false,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            SystemInfo = new WindowsSystemInformation { WindowsDirectory = @"D:\Windows" }
        };

        var identity = resolver.Resolve(target);

        Assert.Equal(0, onlineReader.BiosReadCalls);
        Assert.Equal(1, offlineReader.MachineIdentityCalls);
        Assert.Equal("Lenovo_ThinkPad_T14_Gen_3", identity.FolderName);
        Assert.Equal("Offline SYSTEM Hive (SystemInformation)", identity.Source);
    }

    [Fact]
    public void Resolve_OfflineTargetWithNoModelAndOnlyComputerName_FallsBackToComputerName()
    {
        var onlineReader = new RecordingOnlineReader("HostMfg", "HostModel");
        var offlineReader = new StubOfflineRegistryReader(
            new OfflineMachineIdentityResult(true, "To be filled by O.E.M.", "System Product Name", null, "REPAIR-BENCH-04", null));

        var resolver = new MachineModelResolver(onlineReader, offlineReader);
        var target = new WindowsInstallation
        {
            Id = "offline-e",
            IsCurrentWindows = false,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            SystemInfo = new WindowsSystemInformation { WindowsDirectory = @"E:\Windows" }
        };

        var identity = resolver.Resolve(target);

        Assert.Equal(0, onlineReader.BiosReadCalls);
        Assert.Equal("REPAIR-BENCH-04", identity.FolderName);
    }

    [Fact]
    public void Resolve_OfflineTargetWithoutAnyIdentity_UsesOfflineWindowsFallbackWithoutFabrication()
    {
        var onlineReader = new RecordingOnlineReader("HostMfg", "HostModel");
        var offlineReader = new StubOfflineRegistryReader(
            new OfflineMachineIdentityResult(false, null, null, null, null, "Hive missing"));

        var resolver = new MachineModelResolver(onlineReader, offlineReader);
        var target = new WindowsInstallation
        {
            Id = "offline-f",
            IsCurrentWindows = false,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            SystemInfo = new WindowsSystemInformation { WindowsDirectory = @"F:\Windows" }
        };

        var identity = resolver.Resolve(target);

        Assert.Equal(0, onlineReader.BiosReadCalls);
        Assert.Equal("Offline_Windows", identity.FolderName);
    }

    [Fact]
    public void Resolve_OnlineTargetWithPlaceholderOemStrings_DoesNotFabricateModelAndUsesUnknownSystem()
    {
        var onlineReader = new RecordingOnlineReader("Default string", "To be filled by O.E.M.");
        var offlineReader = new StubOfflineRegistryReader(
            new OfflineMachineIdentityResult(false, null, null, null, null, null));

        var resolver = new MachineModelResolver(onlineReader, offlineReader);
        var target = new WindowsInstallation
        {
            Id = "online-c",
            IsCurrentWindows = true,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            SystemInfo = new WindowsSystemInformation
            {
                WindowsDirectory = @"C:\Windows",
                ComputerName = null
            }
        };

        var identity = resolver.Resolve(target);

        Assert.Equal(1, onlineReader.BiosReadCalls);
        Assert.Equal(0, offlineReader.MachineIdentityCalls);
        Assert.Equal("Unknown_System", identity.FolderName);
    }

    [Fact]
    public void SanitizeFolderName_RemovesInvalidCharsAndAvoidsManufacturerDuplication()
    {
        Assert.Equal("Dell_Latitude_5430", MachineModelResolver.SanitizeFolderName("Dell Inc.", "Dell Latitude 5430"));
        Assert.Equal("ASUS_ROG_Zephyrus_G14", MachineModelResolver.SanitizeFolderName("ASUSTeK", "ASUS ROG: Zephyrus/G14"));
    }
}
