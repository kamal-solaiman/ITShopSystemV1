using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Parameters controlling a driver package extraction run.
/// </summary>
public sealed record DriverExtractionRequest
{
    public required WindowsInstallation TargetWindows { get; init; }
    public required IReadOnlyList<DriverPackageInfo> Packages { get; init; }
    public DriverExtractionMode Mode { get; init; } = DriverExtractionMode.All;
    public DriverPackageCategory? CategoryFilter { get; init; }
    public required string DestinationRoot { get; init; }
    public bool PreservePackageStructure { get; init; } = true;
    public bool VerifyExtractedFiles { get; init; } = true;
    public ExistingDestinationBehavior ExistingBehavior { get; init; } = ExistingDestinationBehavior.FailIfExists;
    public string? ComputerModelOverride { get; init; }
}
