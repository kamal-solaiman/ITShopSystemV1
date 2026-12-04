namespace ITShopSystemV1.Modules.Drivers.Models;

/// <summary>
/// Entry displayed in the Drivers Activity Log panel.
/// </summary>
public sealed record ActivityLogEntry
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public required ActivityLogLevel Level { get; init; }
    public required string Category { get; init; }
    public required string Message { get; init; }

    public string FormattedTime => Timestamp.ToString("HH:mm:ss");
}
