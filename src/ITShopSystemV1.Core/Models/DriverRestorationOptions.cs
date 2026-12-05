using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Parameters controlling a Phase 6 driver restoration run against the currently running or an offline Windows installation.
/// </summary>
public sealed record DriverRestorationOptions
{
    public required string BackupRootPath { get; init; }
    public required WindowsInstallation TargetWindows { get; init; }
    public DriverRestorationMode Mode { get; init; } = DriverRestorationMode.All;
    public IReadOnlyList<BackupDiscoveryPackage> SelectedPackages { get; init; } = Array.Empty<BackupDiscoveryPackage>();
    public DriverPackageCategory? CategoryFilter { get; init; }
    public string? DeviceSearchFilter { get; init; }
    public IReadOnlyList<DriverPackageInfo> ExistingInstalledPackages { get; init; } = Array.Empty<DriverPackageInfo>();
    public bool SkipOlderDrivers { get; init; } = true;
    public bool SkipUnsignedOrInvalid { get; init; } = true;
    public bool RequireSha256Verification { get; init; } = true;
}
