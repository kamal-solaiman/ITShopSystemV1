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
    [InlineData("HIDClass", "{745a17a0-74d3-11d0-b6fe-00a0c90f57da}", "HID Precision Touchpad", "ELAN", DriverPackageCategory.HID)]
    [InlineData("System", "{4d36e97d-e325-11ce-bfc1-08002be10318}", "Intel(R) SMBus Controller", "Intel", DriverPackageCategory.Chipset)]
    [InlineData("System", "{4d36e97d-e325-11ce-bfc1-08002be10318}", "ACPI Fixed Feature Button", "Microsoft", DriverPackageCategory.System)]
    [InlineData("Firmware", "{f2e7dd72-6468-4e36-b6f1-6488f42c1b52}", "System Firmware", "Dell", DriverPackageCategory.Firmware)]
    [InlineData("CustomVendor", "", "Mystery Controller", "Vendor", DriverPackageCategory.Other)]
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
}
