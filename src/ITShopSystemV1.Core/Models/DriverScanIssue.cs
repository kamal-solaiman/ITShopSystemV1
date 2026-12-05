namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Diagnostic warning or error captured for a specific INF or directory during scanning.
/// </summary>
public sealed record DriverScanIssue
{
    public required string SourcePath { get; init; }
    public required string Message { get; init; }
    public bool IsError { get; init; }
}
