namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// Partition table style for a physical disk or partition.
/// </summary>
public enum PartitionTableStyle
{
    Unknown = 0,
    Mbr = 1,
    Gpt = 2,
    Raw = 3
}
