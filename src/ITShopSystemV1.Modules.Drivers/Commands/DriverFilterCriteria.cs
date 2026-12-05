using ITShopSystemV1.Modules.Drivers.Models;

namespace ITShopSystemV1.Modules.Drivers.Commands;

/// <summary>
/// Encapsulates active search and multi-facet filter criteria for the Drivers DataGrid.
/// </summary>
public sealed record DriverFilterCriteria
{
    public const string AllOption = "All";

    public string SearchText { get; init; } = string.Empty;
    public DriverCategory Category { get; init; } = DriverCategory.All;
    public string Manufacturer { get; init; } = AllOption;
    public string Architecture { get; init; } = AllOption;
    public DriverAnalysisStatus Status { get; init; } = DriverAnalysisStatus.All;
    public string Source { get; init; } = AllOption;

    public bool Matches(DriverPackageItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (Category != DriverCategory.All && item.Category != Category)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Manufacturer) &&
            !string.Equals(Manufacturer, AllOption, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(item.Manufacturer, Manufacturer, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Architecture) &&
            !string.Equals(Architecture, AllOption, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(item.Architecture, Architecture, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (Status != DriverAnalysisStatus.All && item.Status != Status)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Source) &&
            !string.Equals(Source, AllOption, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(item.PackageSource, Source, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var term = SearchText.Trim();
            var matchesHardwareId = item.HardwareIds.Any(
                hwId => hwId.Contains(term, StringComparison.OrdinalIgnoreCase));

            var matchesText =
                item.DriverName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.InfName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.OriginalInfName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                matchesHardwareId;

            if (!matchesText)
            {
                return false;
            }
        }

        return true;
    }
}
