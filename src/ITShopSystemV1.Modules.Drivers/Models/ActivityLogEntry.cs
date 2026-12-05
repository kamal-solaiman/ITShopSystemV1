namespace ITShopSystemV1.Modules.Drivers.Models;

/// <summary>
/// Entry displayed in the Drivers Activity Log panel.
/// </summary>
public sealed record ActivityLogEntry
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public required ActivityLogLevel Level { get; init; }
    public required string Operation { get; init; }
    public required string Message { get; init; }

    public string FormattedTime => Timestamp.ToString("HH:mm:ss");

    public string LevelDisplay => Level switch
    {
        ActivityLogLevel.Info => "INFO",
        ActivityLogLevel.Warning => "WARNING",
        ActivityLogLevel.Error => "ERROR",
        _ => Level.ToString().ToUpperInvariant()
    };

    public string ToFormattedLine() =>
        $"[{Timestamp:yyyy-MM-dd HH:mm:ss}] [{LevelDisplay}] [{Operation}] {Message}";
}
