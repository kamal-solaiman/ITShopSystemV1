using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Represents metadata collected for a single installed or staged Windows driver package.
/// </summary>
public sealed record DriverPackageInfo
{
    public required string Id { get; init; }
    public string DriverName { get; init; } = "Unavailable";
    public string InfName { get; init; } = "Unavailable";
    public string OriginalInfName { get; init; } = string.Empty;
    public string PublishedInfName { get; init; } = string.Empty;
    public string ProviderName { get; init; } = "Unavailable";
    public string ManufacturerName { get; init; } = "Unavailable";
    public string Version { get; init; } = "Unavailable";
    public string Date { get; init; } = "Unavailable";
    public DriverPackageCategory Category { get; init; } = DriverPackageCategory.Other;
    public string DriverClass { get; init; } = "Unavailable";
    public string ClassGuid { get; init; } = string.Empty;
    public string Architecture { get; init; } = "Unavailable";
    public string InfPath { get; init; } = string.Empty;
    public string PackageSource { get; init; } = string.Empty;
    public string PackageLocation { get; init; } = string.Empty;
    public string CatalogFile { get; init; } = string.Empty;
    public string DigitalSignature { get; init; } = "Unavailable";
    public long SizeBytes { get; init; }
    public bool IsInbox { get; init; }

    /// <summary>
    /// Whether an installed device is currently bound to this package (online scans only):
    /// true = bound, false = not bound, null = unknown (e.g. offline Windows installation).
    /// </summary>
    public bool? IsInUse { get; init; }
    public bool IsPublishedOem => !string.IsNullOrWhiteSpace(PublishedInfName);
    public IReadOnlyList<string> HardwareIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> DeviceDescriptions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> IncludedFiles { get; init; } = Array.Empty<string>();
    public DriverPackageStatus Status { get; init; } = DriverPackageStatus.Analyzed;
    public string StatusReason { get; init; } = string.Empty;
}
