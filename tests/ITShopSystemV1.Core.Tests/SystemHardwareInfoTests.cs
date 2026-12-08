using System.Buffers.Binary;
using System.IO;
using System.Text;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Infrastructure.Windows;
using Xunit;

namespace ITShopSystemV1.Core.Tests;

public sealed class SystemHardwareInfoTests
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

    private sealed class StubHardwareProbe : ISystemHardwareProbe
    {
        public byte[]? RawSmbios { get; init; }
        public RegistryBiosSnapshot RegistryBios { get; init; } = new();
        public RegistryOemSupportSnapshot OemSupport { get; init; } = new();
        public FirmwareBootMode BootMode { get; init; } = FirmwareBootMode.Uefi;
        public bool? SecureBootEnabled { get; init; } = true;
        public (string, int) Processor { get; init; } = ("Intel(R) Core(TM) i7-1185G7 @ 3.00GHz", 8);
        public (long, long?) Memory { get; init; } = (16L * 1024 * 1024 * 1024, 10L * 1024 * 1024 * 1024);

        public byte[]? ReadRawSmbiosTable() => RawSmbios;
        public RegistryBiosSnapshot ReadRegistryBiosInfo() => RegistryBios;
        public RegistryOemSupportSnapshot ReadOemSupportInfo() => OemSupport;
        public FirmwareBootMode ReadFirmwareBootMode() => BootMode;
        public bool? ReadSecureBootEnabled() => SecureBootEnabled;
        public (string ProcessorName, int LogicalProcessorCount) ReadProcessorInfo() => Processor;
        public (long TotalBytes, long? AvailableBytes) ReadMemoryInfo() => Memory;
    }

    [Fact]
    public void SmbiosTableParser_ParsesTypes0To3_IncludingExtendedRomUuidAndChassisLockBit()
    {
        var expectedUuid = new Guid("11223344-5566-7788-99AA-BBCCDDEEFF00");
        var tableStream = new MemoryStream();

        // Type 0: BIOS Information (26 bytes formatted, extended ROM = 32 MB)
        var type0 = new byte[0x1A];
        type0[0] = 0;
        type0[1] = 0x1A;
        type0[0x04] = 1; // Vendor
        type0[0x05] = 2; // Version
        type0[0x08] = 3; // Release Date
        type0[0x09] = 0xFF; // Extended size indicator
        type0[0x14] = 1; // BIOS Major
        type0[0x15] = 28; // BIOS Minor
        type0[0x16] = 1; // EC Major
        type0[0x17] = 14; // EC Minor
        BinaryPrimitives.WriteUInt16LittleEndian(type0.AsSpan(0x18, 2), 32); // unit=0 (MB), size=32
        WriteSmbiosStruct(tableStream, type0, "Dell Inc.", "1.28.0", "04/15/2025");

        // Structure with empty string table (e.g. Type 99 dummy) to verify double-null advance
        var dummy = new byte[6];
        dummy[0] = 99;
        dummy[1] = 6;
        WriteSmbiosStruct(tableStream, dummy);

        // Type 1: System Information (27 bytes formatted)
        var type1 = new byte[0x1B];
        type1[0] = 1;
        type1[1] = 0x1B;
        type1[0x04] = 1; // Manufacturer
        type1[0x05] = 2; // Product Name
        type1[0x06] = 3; // Version
        type1[0x07] = 4; // Serial Number
        expectedUuid.TryWriteBytes(type1.AsSpan(0x08, 16));
        type1[0x19] = 5; // SKU
        type1[0x1A] = 6; // Family
        WriteSmbiosStruct(tableStream, type1, "Dell Inc.", "Latitude 5420", "Not Specified", "H123456", "0A20", "Latitude");

        // Type 2: Baseboard Information
        var type2 = new byte[0x09];
        type2[0] = 2;
        type2[1] = 0x09;
        type2[0x04] = 1;
        type2[0x05] = 2;
        type2[0x06] = 3;
        type2[0x07] = 4;
        type2[0x08] = 5;
        WriteSmbiosStruct(tableStream, type2, "Dell Inc.", "054CCV", "A01", "/H123456/CN123/", "BOARD-TAG");

        // Type 3: Chassis Information (Notebook = 10, lock bit 7 set -> 0x8A)
        var type3 = new byte[0x09];
        type3[0] = 3;
        type3[1] = 0x09;
        type3[0x04] = 1;
        type3[0x05] = 0x8A;
        type3[0x07] = 2;
        type3[0x08] = 3;
        WriteSmbiosStruct(tableStream, type3, "Dell Inc.", "H123456", "CORP-9042");

        // Type 127: End-of-table
        var type127 = new byte[4];
        type127[0] = 127;
        type127[1] = 4;
        WriteSmbiosStruct(tableStream, type127);

        var raw = WrapRawSmbiosHeader(3, 4, tableStream.ToArray());
        var parsed = SmbiosTableParser.Parse(raw);

        Assert.True(parsed.IsParsed);
        Assert.Equal("3.4", parsed.SmbiosVersion);
        Assert.Equal("Dell Inc.", parsed.BiosVendor);
        Assert.Equal("1.28.0", parsed.BiosVersion);
        Assert.Equal("04/15/2025", parsed.BiosReleaseDate);
        Assert.Equal("32 MB", parsed.BiosRomSize);
        Assert.Equal("1.28", parsed.BiosMajorMinorRelease);
        Assert.Equal("1.14", parsed.EcFirmwareVersion);
        Assert.Equal("Dell Inc.", parsed.SystemManufacturer);
        Assert.Equal("Latitude 5420", parsed.SystemProductName);
        Assert.Equal("H123456", parsed.SystemSerialNumber);
        Assert.Equal(expectedUuid.ToString("D").ToUpperInvariant(), parsed.SystemUuid);
        Assert.Equal("0A20", parsed.SystemSku);
        Assert.Equal("Latitude", parsed.SystemFamily);
        Assert.Equal("054CCV", parsed.BaseBoardProduct);
        Assert.Equal("A01", parsed.BaseBoardVersion);
        Assert.Equal("Notebook", parsed.ChassisType);
        Assert.Equal("CORP-9042", parsed.ChassisAssetTag);
    }

    [Fact]
    public void SmbiosTableParser_HandlesEmptyAndTruncatedBuffersSafely()
    {
        Assert.False(SmbiosTableParser.Parse(ReadOnlySpan<byte>.Empty).IsParsed);
        Assert.False(SmbiosTableParser.Parse(new byte[5]).IsParsed);
        Assert.False(SmbiosTableParser.Parse(new byte[12]).IsParsed);
    }

    [Fact]
    public void ManufacturerInfoEnricher_ComputesDellExpressServiceCode_AndBuildsVendorProfiles()
    {
        Assert.Equal("370-692-704-58", ManufacturerInfoEnricher.TryComputeDellExpressServiceCode("H123456"));
        Assert.Equal(string.Empty, ManufacturerInfoEnricher.TryComputeDellExpressServiceCode("INVALID-TAG-LONG"));
        Assert.Equal(string.Empty, ManufacturerInfoEnricher.CleanValue("To be filled by O.E.M."));
        Assert.Equal(string.Empty, ManufacturerInfoEnricher.CleanValue("Default string"));

        var dellService = new SystemHardwareInfoService(
            new StubHardwareProbe
            {
                RawSmbios = BuildSimpleSystemSmbios("Dell Inc.", "Latitude 5420", "To be filled by O.E.M.", "H123456", "0A20", "Latitude", "054CCV")
            },
            new NullLogger());

        var dell = dellService.GetSystemHardwareInfo();
        Assert.Equal("Dell", dell.VendorProfileName);
        Assert.Equal("Service Tag (S/N)", dell.SerialNumberLabel);
        Assert.Equal("370-692-704-58", dell.ExpressServiceCode);
        Assert.Equal(string.Empty, dell.SystemVersion);
        Assert.Contains(dell.ManufacturerHighlights, h => h.Label == "Express Service Code" && h.Value == "370-692-704-58");

        var hpService = new SystemHardwareInfoService(
            new StubHardwareProbe
            {
                RawSmbios = BuildSimpleSystemSmbios("HP", "HP EliteBook 840 G8", "", "5CG1234567", "3G2N4EA#ABA", "103C_5336AN", "880D")
            },
            new NullLogger());

        var hp = hpService.GetSystemHardwareInfo();
        Assert.Equal("HP", hp.VendorProfileName);
        Assert.Equal("System Board ID (SSID)", hp.BaseBoardProductLabel);
        Assert.Contains(hp.ManufacturerHighlights, h => h.Label == "Product Number (SKU)" && h.Value == "3G2N4EA#ABA");
        Assert.Contains(hp.ManufacturerHighlights, h => h.Label == "System Board ID (SSID)" && h.Value == "880D");

        var lenovoService = new SystemHardwareInfoService(
            new StubHardwareProbe
            {
                RawSmbios = BuildSimpleSystemSmbios("LENOVO", "20W0002AUS", "ThinkPad T14 Gen 2i", "PF2ABCDE", "LENOVO_MT_20W0", "ThinkPad T14 Gen 2i", "20W0002AUS")
            },
            new NullLogger());

        var lenovo = lenovoService.GetSystemHardwareInfo();
        Assert.Equal("Lenovo", lenovo.VendorProfileName);
        Assert.Contains(lenovo.ManufacturerHighlights, h => h.Label == "Marketing Model" && h.Value == "ThinkPad T14 Gen 2i");
        Assert.Contains(lenovo.ManufacturerHighlights, h => h.Label == "Machine Type Model (MTM)" && h.Value == "20W0002AUS");
    }

    [Fact]
    public void SystemHardwareInfoService_FallsBackToRegistryBios_WhenSmbiosUnavailable()
    {
        var service = new SystemHardwareInfoService(
            new StubHardwareProbe
            {
                RawSmbios = null,
                RegistryBios = new RegistryBiosSnapshot
                {
                    IsAvailable = true,
                    SystemManufacturer = "ASUSTeK COMPUTER INC.",
                    SystemProductName = "ROG Strix G15",
                    BiosVendor = "American Megatrends Inc.",
                    BiosVersion = "G513QM.331",
                    BiosReleaseDate = "02/24/2023",
                    BaseBoardManufacturer = "ASUSTeK COMPUTER INC.",
                    BaseBoardProduct = "G513QM"
                },
                BootMode = FirmwareBootMode.Uefi,
                SecureBootEnabled = false
            },
            new NullLogger());

        var info = service.GetSystemHardwareInfo();
        Assert.Equal("ASUS", info.VendorProfileName);
        Assert.Equal("ASUSTeK COMPUTER INC.", info.Manufacturer);
        Assert.Equal("ROG Strix G15", info.Model);
        Assert.Equal("G513QM.331", info.BiosVersion);
        Assert.Equal("02/24/2023", info.BiosReleaseDate);
        Assert.Equal("UEFI", info.DisplayBootMode);
        Assert.Equal("Disabled", info.DisplaySecureBoot);
        Assert.Contains("Registry BIOS", info.DataSources);
    }

    private static byte[] BuildSimpleSystemSmbios(
        string manufacturer,
        string model,
        string version,
        string serial,
        string sku,
        string family,
        string boardProduct)
    {
        var ms = new MemoryStream();
        var t1 = new byte[0x1B];
        t1[0] = 1;
        t1[1] = 0x1B;
        t1[0x04] = 1;
        t1[0x05] = 2;
        t1[0x06] = 3;
        t1[0x07] = 4;
        t1[0x19] = 5;
        t1[0x1A] = 6;
        WriteSmbiosStruct(ms, t1, manufacturer, model, version, serial, sku, family);

        var t2 = new byte[0x08];
        t2[0] = 2;
        t2[1] = 0x08;
        t2[0x04] = 1;
        t2[0x05] = 2;
        WriteSmbiosStruct(ms, t2, manufacturer, boardProduct);

        return WrapRawSmbiosHeader(3, 3, ms.ToArray());
    }

    private static void WriteSmbiosStruct(MemoryStream stream, byte[] formatted, params string[] strings)
    {
        stream.Write(formatted, 0, formatted.Length);
        if (strings.Length == 0)
        {
            stream.WriteByte(0);
            stream.WriteByte(0);
            return;
        }

        foreach (var s in strings)
        {
            var bytes = Encoding.Latin1.GetBytes(s);
            stream.Write(bytes, 0, bytes.Length);
            stream.WriteByte(0);
        }

        stream.WriteByte(0);
    }

    private static byte[] WrapRawSmbiosHeader(byte major, byte minor, byte[] tableData)
    {
        var result = new byte[8 + tableData.Length];
        result[1] = major;
        result[2] = minor;
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4, 4), (uint)tableData.Length);
        tableData.CopyTo(result, 8);
        return result;
    }
}
