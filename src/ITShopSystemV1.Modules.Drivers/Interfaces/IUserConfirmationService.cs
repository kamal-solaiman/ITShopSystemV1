namespace ITShopSystemV1.Modules.Drivers.Interfaces;

public enum ExistingDestinationChoice
{
    Cancel = 0,
    Overwrite = 1,
    SkipExisting = 2
}

public sealed record DriverRestorationConfirmationInfo
{
    public required string TargetWindowsDisplay { get; init; }
    public required string TargetWindowsPath { get; init; }
    public required bool IsOnlineTarget { get; init; }
    public required string RestorationMethod { get; init; }
    public required int PackageCount { get; init; }
    public required int WarningCount { get; init; }
    public required int IncompatibleSkippedCount { get; init; }
    public string SampleWarnings { get; init; } = string.Empty;
}

/// <summary>
/// Prompts the user for interactive confirmation decisions (destination overwrite and restoration confirmation).
/// </summary>
public interface IUserConfirmationService
{
    ExistingDestinationChoice ConfirmExistingDestination(int conflictCount, string samplePath);

    bool ConfirmDriverRestoration(DriverRestorationConfirmationInfo info);
}
