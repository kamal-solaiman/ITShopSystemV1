namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// Physical storage media classification derived from bus and seek-penalty descriptors.
/// </summary>
public enum StorageMediaType
{
    Unknown = 0,
    Hdd = 1,
    Ssd = 2,
    NvmeSsd = 3,
    Removable = 4,
    Virtual = 5
}
