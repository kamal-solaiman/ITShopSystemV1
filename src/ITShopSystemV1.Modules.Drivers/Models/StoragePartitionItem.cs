using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Modules.Drivers.Models;

/// <summary>
/// UI model representing a physical disk/partition entry for Windows detection display.
/// </summary>
public sealed record StoragePartitionItem
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string DriveLetter { get; init; } = string.Empty;
    public string RootPath { get; init; } = string.Empty;
    public string PartitionStyle { get; init; } = string.Empty;
    public string MediaType { get; init; } = string.Empty;
    public bool IsAccessible { get; init; }
    public string AccessibilityNote { get; init; } = string.Empty;
    public StoragePartition? SourcePartition { get; init; }

    public override string ToString() => DisplayName;

    public static StoragePartitionItem FromCore(StoragePartition partition)
    {
        ArgumentNullException.ThrowIfNull(partition);

        return new StoragePartitionItem
        {
            Id = partition.Id,
            DisplayName = partition.DisplayName,
            DriveLetter = partition.DriveLetter,
            RootPath = partition.RootPath,
            PartitionStyle = partition.PartitionStyle.ToString(),
            MediaType = partition.IsRemovable ? "Removable" : "Fixed",
            IsAccessible = partition.IsAccessible,
            AccessibilityNote = partition.AccessibilityNote,
            SourcePartition = partition
        };
    }
}
