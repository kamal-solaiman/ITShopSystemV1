using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Summary count of unique extracted packages within a numbered category backup folder.
/// </summary>
public sealed record CategoryExtractionSummary
{
    public DriverPackageCategory Category { get; init; }
    public required string CategoryFolder { get; init; }
    public int PackageCount { get; init; }
}
