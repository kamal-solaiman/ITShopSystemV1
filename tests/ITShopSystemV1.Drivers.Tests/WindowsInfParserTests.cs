using System.IO;
using System.Text;
using ITShopSystemV1.Infrastructure.Drivers;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class WindowsInfParserTests : IDisposable
{
    private readonly string _tempDir;
    private readonly WindowsInfParser _parser = new();

    public WindowsInfParserTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"itshop-inf-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Parse_Utf16LeInf_ExtractsMetadataStringsHardwareIdsAndFiles()
    {
        var infPath = Path.Combine(_tempDir, "iigd_dch.inf");
        var content = """
            ; Graphics driver INF
            [Version]
            Signature="$WINDOWS NT$"
            Class=Display
            ClassGuid={4d36e968-e325-11ce-bfc1-08002be10318}
            Provider=%Intel%
            DriverVer = 01/18/2024, 31.0.101.5186
            CatalogFile.NTamd64 = iigd_dch.cat

            [Manufacturer]
            %Intel% = IntelGfx, NTamd64.10.0

            [IntelGfx.NTamd64.10.0]
            %iTGL_GT2% = iTGLD_w10_DS, PCI\VEN_8086&DEV_9A49, \
                PCI\VEN_8086&DEV_9A40 ; inline comment

            [SourceDisksFiles.amd64]
            igdkmd64.sys = 1
            igd10iumd64.dll = 1

            [Strings]
            Intel = "Intel Corporation"
            iTGL_GT2 = "Intel(R) UHD Graphics"
            """;

        File.WriteAllText(infPath, content, Encoding.Unicode);

        var result = _parser.Parse(infPath);

        Assert.True(result.ParsedSuccessfully);
        Assert.Equal("iigd_dch.inf", result.InfFileName);
        Assert.Equal("Display", result.DriverClass);
        Assert.Equal("{4d36e968-e325-11ce-bfc1-08002be10318}", result.ClassGuid);
        Assert.Equal("Intel Corporation", result.ProviderName);
        Assert.Equal("Intel Corporation", result.ManufacturerName);
        Assert.Equal("01/18/2024", result.Date);
        Assert.Equal("31.0.101.5186", result.Version);
        Assert.Equal("iigd_dch.cat", result.CatalogFile);
        Assert.Equal("x64", result.ArchitectureHint);
        Assert.Equal("Intel(R) UHD Graphics", result.DriverName);
        Assert.Contains(@"PCI\VEN_8086&DEV_9A49", result.HardwareIds);
        Assert.Contains(@"PCI\VEN_8086&DEV_9A40", result.HardwareIds);
        Assert.Contains("igdkmd64.sys", result.ReferencedFiles);
        Assert.Contains("igd10iumd64.dll", result.ReferencedFiles);
    }

    [Fact]
    public void Parse_PreservesSemicolonsInsideQuotes_AndPrefersLocaleStrings()
    {
        var infPath = Path.Combine(_tempDir, "audio.inf");
        var content = """
            [Version]
            Class=MEDIA
            Provider=%Vendor%
            DriverVer=11/14/2023,6.0.9605.1

            [Manufacturer]
            %Vendor%=Models,NTarm64

            [Models.NTarm64]
            %DeviceDesc%=InstallSec, HDAUDIO\FUNC_01&VEN_10EC

            [Strings]
            Vendor="Generic"
            DeviceDesc="Fallback Audio"

            [Strings.0409]
            Vendor="Realtek; Audio Corp"
            DeviceDesc="Realtek High Definition Audio"
            """;

        File.WriteAllText(infPath, content, Encoding.UTF8);

        var result = _parser.Parse(infPath);

        Assert.True(result.ParsedSuccessfully);
        Assert.Equal("Realtek; Audio Corp", result.ProviderName);
        Assert.Equal("Realtek High Definition Audio", result.DriverName);
        Assert.Equal("ARM64", result.ArchitectureHint);
    }

    [Fact]
    public void Parse_MissingFile_ReturnsFailureGracefully()
    {
        var result = _parser.Parse(Path.Combine(_tempDir, "missing.inf"));

        Assert.False(result.ParsedSuccessfully);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }
}
