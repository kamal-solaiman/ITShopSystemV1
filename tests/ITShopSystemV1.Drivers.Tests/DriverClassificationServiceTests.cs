using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Infrastructure.Drivers;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class DriverClassificationServiceTests
{
    private readonly DriverClassificationService _classifier = new();

    [Theory]
    [InlineData("Display", "{4d36e968-e325-11ce-bfc1-08002be10318}", "Intel UHD", "Intel", DriverPackageCategory.Display)]
    [InlineData("MEDIA", "{4d36e96c-e325-11ce-bfc1-08002be10318}", "Realtek Audio", "Realtek", DriverPackageCategory.Audio)]
    [InlineData("Net", "{4d36e972-e325-11ce-bfc1-08002be10318}", "Intel Wi-Fi 6E", "Intel", DriverPackageCategory.Network)]
    [InlineData("Bluetooth", "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}", "Intel Wireless Bluetooth", "Intel", DriverPackageCategory.Bluetooth)]
    [InlineData("SCSIAdapter", "{4d36e97b-e325-11ce-bfc1-08002be10318}", "Standard NVM Express", "Microsoft", DriverPackageCategory.Storage)]
    [InlineData("USB", "{36fc9e60-c465-11cf-8056-444553540000}", "USB xHCI Host", "Microsoft", DriverPackageCategory.USB)]
    [InlineData("HIDClass", "{745a17a0-74d3-11d0-b6fe-00a0c90f57da}", "HID Precision Touchpad", "ELAN", DriverPackageCategory.Mouse)]
    [InlineData("HIDClass", "{745a17a0-74d3-11d0-b6fe-00a0c90f57da}", "HID Keyboard Filter", "ASUS", DriverPackageCategory.Keyboard)]
    [InlineData("HIDClass", "{745a17a0-74d3-11d0-b6fe-00a0c90f57da}", "HID-compliant game controller", "Generic", DriverPackageCategory.HID)]
    [InlineData("Volume", "{71a27cdd-812a-11d0-bec7-08002be2092f}", "Generic volume shadow copy", "Microsoft", DriverPackageCategory.Volume)]
    [InlineData("Processor", "{50127dc3-0f36-415e-a6cc-4cb3be910b65}", "Intel(R) Processor", "Intel", DriverPackageCategory.Processor)]
    [InlineData("MEDIA", "{4d36e96c-e325-11ce-bfc1-08002be10318}", "Intel Smart Sound Technology", "Intel", DriverPackageCategory.Audio)]
    [InlineData("System", "{4d36e97d-e325-11ce-bfc1-08002be10318}", "Intel(R) SMBus Controller", "Intel", DriverPackageCategory.Chipset)]
    [InlineData("System", "{4d36e97d-e325-11ce-bfc1-08002be10318}", "ACPI Fixed Feature Button", "Microsoft", DriverPackageCategory.System)]
    [InlineData("Firmware", "{f2e7dd72-6468-4e36-b6f1-6488f42c1b52}", "System Firmware", "Dell", DriverPackageCategory.Firmware)]
    [InlineData("CustomVendor", "", "Mystery Controller", "Vendor", DriverPackageCategory.Other)]
    [InlineData("", "", "", "", DriverPackageCategory.Other)]
    public void Classify_MapsExpectedCategories(
        string driverClass,
        string classGuid,
        string driverName,
        string providerName,
        DriverPackageCategory expected)
    {
        var result = _classifier.Classify(driverClass, classGuid, driverName, providerName, Array.Empty<string>());
        Assert.Equal(expected, result);
    }

    [Fact]
    public void BackupCategoryMapper_MapsAllRefinedCategoriesToNumberedFolders()
    {
        Assert.Equal("01 - Display", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Display));
        Assert.Equal("02 - Net", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Network));
        Assert.Equal("03 - Audio", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Audio));
        Assert.Equal("04 - Mouse", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Mouse));
        Assert.Equal("05 - Keyboard", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Keyboard));
        Assert.Equal("06 - System", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.System));
        Assert.Equal("06 - System", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Chipset));
        Assert.Equal("07 - Storage", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Storage));
        Assert.Equal("08 - Volume", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Volume));
        Assert.Equal("09 - Processor", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Processor));
        Assert.Equal("10 - Bluetooth", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Bluetooth));
        Assert.Equal("11 - USB", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.USB));
        Assert.Equal("12 - Printer", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Printer));
        Assert.Equal("13 - Camera", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Camera));
        Assert.Equal("14 - Monitor", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Monitor));
        Assert.Equal("15 - Firmware", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Firmware));
        Assert.Equal("16 - Other", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.HID));
        Assert.Equal("16 - Other", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Other));
        Assert.Equal("16 - Other", DriverBackupCategoryMapper.GetFolderName(DriverPackageCategory.Unknown));
    }
}
