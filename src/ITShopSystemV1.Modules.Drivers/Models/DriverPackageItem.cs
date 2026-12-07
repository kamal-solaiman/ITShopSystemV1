using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Core.Mvvm;

namespace ITShopSystemV1.Modules.Drivers.Models;

/// <summary>
/// UI model representing a single driver package row in the Drivers DataGrid and Details drawer.
/// </summary>
public sealed class DriverPackageItem : ObservableObject
{
    private bool _isSelected;

    public required string Id { get; init; }
    public required string DriverName { get; init; }
    public required string Manufacturer { get; init; }
    public string Provider { get; init; } = string.Empty;
    public required string Version { get; init; }
    public required string Date { get; init; }
    public required DriverCategory Category { get; init; }
    public string DriverClass { get; init; } = string.Empty;
    public required string InfName { get; init; }
    public string OriginalInfName { get; init; } = string.Empty;
    public string PublishedInfName { get; init; } = string.Empty;
    public string InfPath { get; init; } = string.Empty;
    public string ClassGuid { get; init; } = string.Empty;
    public required string Architecture { get; init; }
    public long SizeBytes { get; init; }
    public bool IsInbox { get; init; }
    public bool? IsInUse { get; init; }
    public string PackageSource { get; init; } = string.Empty;
    public string PackageLocation { get; init; } = string.Empty;
    public string CatalogFile { get; init; } = string.Empty;
    public string DigitalSignature { get; init; } = "Not Detected";
    public IReadOnlyList<string> HardwareIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> DeviceDescriptions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> IncludedFiles { get; init; } = Array.Empty<string>();
    public DriverAnalysisStatus Status { get; init; }
    public string StatusReason { get; init; } = string.Empty;
    public DriverPackageInfo? SourcePackage { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public string DriverClassDisplay => string.IsNullOrWhiteSpace(DriverClass)
        ? Category.ToString()
        : DriverClass;

    public string ManufacturerProviderDisplay => string.IsNullOrWhiteSpace(Provider) ||
        string.Equals(Manufacturer, Provider, StringComparison.OrdinalIgnoreCase)
            ? Manufacturer
            : $"{Manufacturer} / {Provider}";

    public string InfDisplay => string.IsNullOrWhiteSpace(OriginalInfName) ||
        string.Equals(InfName, OriginalInfName, StringComparison.OrdinalIgnoreCase)
            ? InfName
            : $"{InfName} ({OriginalInfName})";

    public string PackageLocationDisplay => !string.IsNullOrWhiteSpace(PackageLocation)
        ? PackageLocation
        : (string.IsNullOrWhiteSpace(PackageSource) ? "Not Detected" : PackageSource);

    public string ClassGuidDisplay => string.IsNullOrWhiteSpace(ClassGuid) ? "Not Detected" : ClassGuid;
    public string DigitalSignatureDisplay => string.IsNullOrWhiteSpace(DigitalSignature) ? "Not Detected" : DigitalSignature;

    public string FormattedSize => FormatBytes(SizeBytes);

    public string StatusDisplay => Status switch
    {
        DriverAnalysisStatus.Analyzed => "Analyzed",
        DriverAnalysisStatus.Extractable => "Extractable",
        DriverAnalysisStatus.FailedAnalysis => "Failed Analysis",
        DriverAnalysisStatus.Skipped => "Skipped",
        DriverAnalysisStatus.PreviewSample => "UI Test",
        _ => Status.ToString()
    };

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        string[] units = ["B", "KB", "MB", "GB"];
        double size = bytes;
        var unitIndex = 0;

        while (size >= 1024 && unitIndex < units.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }

        return unitIndex == 0
            ? $"{size:0} {units[unitIndex]}"
            : $"{size:0.##} {units[unitIndex]}";
    }

    public static DriverPackageItem FromCore(DriverPackageInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);

        return new DriverPackageItem
        {
            Id = info.Id,
            DriverName = info.DriverName,
            Manufacturer = info.ManufacturerName,
            Provider = info.ProviderName,
            Version = info.Version,
            Date = info.Date,
            Category = MapCategory(info.Category),
            DriverClass = info.DriverClass,
            InfName = info.InfName,
            OriginalInfName = info.OriginalInfName,
            PublishedInfName = info.PublishedInfName,
            InfPath = info.InfPath,
            ClassGuid = info.ClassGuid,
            Architecture = info.Architecture,
            SizeBytes = info.SizeBytes,
            IsInbox = info.IsInbox,
            IsInUse = info.IsInUse,
            PackageSource = info.PackageSource,
            PackageLocation = info.PackageLocation,
            CatalogFile = info.CatalogFile,
            DigitalSignature = info.DigitalSignature,
            HardwareIds = info.HardwareIds,
            DeviceDescriptions = info.DeviceDescriptions,
            IncludedFiles = info.IncludedFiles,
            Status = MapStatus(info.Status),
            StatusReason = info.StatusReason,
            SourcePackage = info
        };
    }

    public DriverPackageInfo ToCorePackage()
    {
        if (SourcePackage is not null)
        {
            return SourcePackage;
        }

        return new DriverPackageInfo
        {
            Id = Id,
            DriverName = DriverName,
            InfName = InfName,
            OriginalInfName = OriginalInfName,
            PublishedInfName = PublishedInfName,
            ProviderName = Provider,
            ManufacturerName = Manufacturer,
            Version = Version,
            Date = Date,
            Category = MapToCoreCategory(Category),
            DriverClass = DriverClass,
            ClassGuid = ClassGuid,
            Architecture = Architecture,
            InfPath = InfPath,
            PackageSource = PackageSource,
            PackageLocation = PackageLocation,
            CatalogFile = CatalogFile,
            DigitalSignature = DigitalSignature,
            SizeBytes = SizeBytes,
            IsInbox = IsInbox,
            IsInUse = IsInUse,
            HardwareIds = HardwareIds,
            DeviceDescriptions = DeviceDescriptions,
            IncludedFiles = IncludedFiles,
            Status = MapToCoreStatus(Status),
            StatusReason = StatusReason
        };
    }

    public static DriverPackageCategory MapToCoreCategory(DriverCategory category) => category switch
    {
        DriverCategory.Display => DriverPackageCategory.Display,
        DriverCategory.Audio => DriverPackageCategory.Audio,
        DriverCategory.Network => DriverPackageCategory.Network,
        DriverCategory.Bluetooth => DriverPackageCategory.Bluetooth,
        DriverCategory.Chipset => DriverPackageCategory.Chipset,
        DriverCategory.Storage => DriverPackageCategory.Storage,
        DriverCategory.USB => DriverPackageCategory.USB,
        DriverCategory.HID => DriverPackageCategory.HID,
        DriverCategory.Keyboard => DriverPackageCategory.Keyboard,
        DriverCategory.Mouse => DriverPackageCategory.Mouse,
        DriverCategory.Printer => DriverPackageCategory.Printer,
        DriverCategory.Camera => DriverPackageCategory.Camera,
        DriverCategory.Monitor => DriverPackageCategory.Monitor,
        DriverCategory.System => DriverPackageCategory.System,
        DriverCategory.Firmware => DriverPackageCategory.Firmware,
        DriverCategory.Volume => DriverPackageCategory.Volume,
        DriverCategory.Processor => DriverPackageCategory.Processor,
        _ => DriverPackageCategory.Other
    };

    private static DriverPackageStatus MapToCoreStatus(DriverAnalysisStatus status) => status switch
    {
        DriverAnalysisStatus.Analyzed => DriverPackageStatus.Analyzed,
        DriverAnalysisStatus.Extractable => DriverPackageStatus.Extractable,
        DriverAnalysisStatus.FailedAnalysis => DriverPackageStatus.FailedAnalysis,
        DriverAnalysisStatus.Skipped => DriverPackageStatus.Skipped,
        _ => DriverPackageStatus.Analyzed
    };

    private static DriverCategory MapCategory(DriverPackageCategory category) => category switch
    {
        DriverPackageCategory.Display => DriverCategory.Display,
        DriverPackageCategory.Audio => DriverCategory.Audio,
        DriverPackageCategory.Network => DriverCategory.Network,
        DriverPackageCategory.Bluetooth => DriverCategory.Bluetooth,
        DriverPackageCategory.Chipset => DriverCategory.Chipset,
        DriverPackageCategory.Storage => DriverCategory.Storage,
        DriverPackageCategory.USB => DriverCategory.USB,
        DriverPackageCategory.HID => DriverCategory.HID,
        DriverPackageCategory.Keyboard => DriverCategory.Keyboard,
        DriverPackageCategory.Mouse => DriverCategory.Mouse,
        DriverPackageCategory.Printer => DriverCategory.Printer,
        DriverPackageCategory.Camera => DriverCategory.Camera,
        DriverPackageCategory.Monitor => DriverCategory.Monitor,
        DriverPackageCategory.System => DriverCategory.System,
        DriverPackageCategory.Firmware => DriverCategory.Firmware,
        DriverPackageCategory.Volume => DriverCategory.Volume,
        DriverPackageCategory.Processor => DriverCategory.Processor,
        _ => DriverCategory.Other
    };

    private static DriverAnalysisStatus MapStatus(DriverPackageStatus status) => status switch
    {
        DriverPackageStatus.Analyzed => DriverAnalysisStatus.Analyzed,
        DriverPackageStatus.Extractable => DriverAnalysisStatus.Extractable,
        DriverPackageStatus.FailedAnalysis => DriverAnalysisStatus.FailedAnalysis,
        DriverPackageStatus.Skipped => DriverAnalysisStatus.Skipped,
        _ => DriverAnalysisStatus.Analyzed
    };
}
