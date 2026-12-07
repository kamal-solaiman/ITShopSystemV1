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

    /// <summary>
    /// When true, Microsoft inbox packages (<see cref="DriverPackageInfo.IsInbox"/>) are left out so the backup
    /// only contains third-party drivers that are actually worth restoring.
    /// </summary>
    public bool ExcludeInboxPackages { get; init; }

    /// <summary>
    /// When true (modes All and ByCategory only), only the newest version of each driver is extracted: DriverStore
    /// packages that share the same original INF, class, provider and architecture are compared by driver date and
    /// version, and strictly older ones are skipped. Packages that cannot be compared are always kept. Explicitly
    /// selected packages (mode Selected) are never dropped.
    /// </summary>
    public bool KeepLatestVersionOnly { get; init; }

    /// <summary>
    /// When true (modes All and ByCategory only), only packages that an installed device is bound to
    /// (<see cref="DriverPackageInfo.IsInUse"/> == true) are extracted. Packages whose usage is unknown
    /// (offline Windows) are kept, and explicitly selected packages are never dropped.
    /// </summary>
    public bool ActiveDriversOnly { get; init; }
}
