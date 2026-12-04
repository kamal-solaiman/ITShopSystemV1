using ITShopSystemV1.Modules.Drivers.Interfaces;
using ITShopSystemV1.Modules.Drivers.Models;

namespace ITShopSystemV1.Modules.Drivers.Services;

/// <summary>
/// Supplies limited, explicitly tagged UI preview records so Phase 2 DataGrid layout,
/// selection, sorting, and multi-filter behavior can be inspected before Phase 4 scanning exists.
/// </summary>
public sealed class DriverPreviewDataProvider : IDriverPreviewDataProvider
{
    public IReadOnlyList<DriverPackageItem> GetPreviewDriverPackages() =>
    [
        new()
        {
            Id = "preview-01",
            DriverName = "[Preview] Intel(R) UHD Graphics",
            Manufacturer = "Intel Corporation",
            Provider = "Intel Corporation",
            Version = "31.0.101.5186",
            Date = "2024-01-18",
            Category = DriverCategory.Display,
            InfName = "oem12.inf",
            OriginalInfName = "iigd_dch.inf",
            ClassGuid = "{4d36e968-e325-11ce-bfc1-08002be10318}",
            Architecture = "x64",
            SizeBytes = 648_250_000,
            PackageSource = "UI Design Preview (Phase 2)",
            CatalogFile = "iigd_dch.cat",
            DigitalSignature = "Preview Sample Only",
            HardwareIds = @"PCI\VEN_8086&DEV_9A49",
            Status = DriverAnalysisStatus.PreviewSample,
            IsPreviewData = true
        },
        new()
        {
            Id = "preview-02",
            DriverName = "[Preview] Realtek High Definition Audio",
            Manufacturer = "Realtek",
            Provider = "Realtek Semiconductor Corp.",
            Version = "6.0.9605.1",
            Date = "2023-11-14",
            Category = DriverCategory.Audio,
            InfName = "oem18.inf",
            OriginalInfName = "hdxrt.inf",
            ClassGuid = "{4d36e96c-e325-11ce-bfc1-08002be10318}",
            Architecture = "x64",
            SizeBytes = 142_800_000,
            PackageSource = "UI Design Preview (Phase 2)",
            CatalogFile = "hdxrt.cat",
            DigitalSignature = "Preview Sample Only",
            HardwareIds = @"HDAUDIO\FUNC_01&VEN_10EC&DEV_0256",
            Status = DriverAnalysisStatus.PreviewSample,
            IsPreviewData = true
        },
        new()
        {
            Id = "preview-03",
            DriverName = "[Preview] Intel(R) Wi-Fi 6E AX211 160MHz",
            Manufacturer = "Intel Corporation",
            Provider = "Intel Corporation",
            Version = "23.30.0.6",
            Date = "2024-02-05",
            Category = DriverCategory.Network,
            InfName = "oem24.inf",
            OriginalInfName = "netwtw12.inf",
            ClassGuid = "{4d36e972-e325-11ce-bfc1-08002be10318}",
            Architecture = "x64",
            SizeBytes = 24_600_000,
            PackageSource = "UI Design Preview (Phase 2)",
            CatalogFile = "netwtw12.cat",
            DigitalSignature = "Preview Sample Only",
            HardwareIds = @"PCI\VEN_8086&DEV_51F0",
            Status = DriverAnalysisStatus.PreviewSample,
            IsPreviewData = true
        },
        new()
        {
            Id = "preview-04",
            DriverName = "[Preview] Samsung NVMe Controller",
            Manufacturer = "Samsung Electronics",
            Provider = "Samsung Electronics Co., Ltd.",
            Version = "3.3.0.2003",
            Date = "2023-06-21",
            Category = DriverCategory.Storage,
            InfName = "oem31.inf",
            OriginalInfName = "secnvme.inf",
            ClassGuid = "{4d36e97b-e325-11ce-bfc1-08002be10318}",
            Architecture = "x64",
            SizeBytes = 4_120_000,
            PackageSource = "UI Design Preview (Phase 2)",
            CatalogFile = "secnvme.cat",
            DigitalSignature = "Preview Sample Only",
            HardwareIds = @"PCI\VEN_144D&DEV_A808",
            Status = DriverAnalysisStatus.PreviewSample,
            IsPreviewData = true
        },
        new()
        {
            Id = "preview-05",
            DriverName = "[Preview] Qualcomm(R) USB4 Host Router",
            Manufacturer = "Qualcomm",
            Provider = "Qualcomm Technologies, Inc.",
            Version = "1.0.2140.0",
            Date = "2024-04-10",
            Category = DriverCategory.USB,
            InfName = "oem44.inf",
            OriginalInfName = "qcusb4.inf",
            ClassGuid = "{36fc9e60-c465-11cf-8056-444553540000}",
            Architecture = "ARM64",
            SizeBytes = 8_750_000,
            PackageSource = "UI Design Preview (Phase 2)",
            CatalogFile = "qcusb4.cat",
            DigitalSignature = "Preview Sample Only",
            HardwareIds = @"ACPI\QCOM0A12",
            Status = DriverAnalysisStatus.PreviewSample,
            IsPreviewData = true
        }
    ];
}
