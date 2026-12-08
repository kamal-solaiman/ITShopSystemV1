namespace ITShopSystemV1.Core.Models;

/// <summary>
/// A labeled hardware or manufacturer-specific attribute presented on the dashboard.
/// </summary>
public sealed record HardwareDetailItem
{
    public required string Label { get; init; }
    public required string Value { get; init; }
    public string Note { get; init; } = string.Empty;
    public bool IsHighlight { get; init; }
}
