namespace ITShopSystemV1.Modules.Drivers.Models;

/// <summary>
/// UI model representing a physical disk/partition entry for Windows detection display.
/// </summary>
public sealed record StoragePartitionItem
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string DriveLetter { get; init; } = string.Empty;
    public string PartitionStyle { get; init; } = string.Empty;
    public string MediaType { get; init; } = string.Empty;
    public bool IsAccessible { get; init; }

    public override string ToString() => DisplayName;
}
