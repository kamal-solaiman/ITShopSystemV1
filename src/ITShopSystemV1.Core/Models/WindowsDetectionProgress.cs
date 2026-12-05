namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Reports incremental progress during storage discovery and Windows detection.
/// </summary>
public sealed record WindowsDetectionProgress
{
    public double Percentage { get; init; }
    public string Stage { get; init; } = string.Empty;
    public string CurrentPath { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}
