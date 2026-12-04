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
    public required string InfName { get; init; }
    public string OriginalInfName { get; init; } = string.Empty;
    public string ClassGuid { get; init; } = string.Empty;
    public required string Architecture { get; init; }
    public long SizeBytes { get; init; }
    public string PackageSource { get; init; } = string.Empty;
    public string CatalogFile { get; init; } = string.Empty;
    public string DigitalSignature { get; init; } = string.Empty;
    public string HardwareIds { get; init; } = string.Empty;
    public DriverAnalysisStatus Status { get; init; }
    public bool IsPreviewData { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public string FormattedSize => FormatBytes(SizeBytes);

    public string StatusDisplay => Status switch
    {
        DriverAnalysisStatus.Analyzed => "Analyzed",
        DriverAnalysisStatus.Extractable => "Extractable",
        DriverAnalysisStatus.FailedAnalysis => "Failed Analysis",
        DriverAnalysisStatus.Skipped => "Skipped",
        DriverAnalysisStatus.PreviewSample => "UI Preview",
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
}
