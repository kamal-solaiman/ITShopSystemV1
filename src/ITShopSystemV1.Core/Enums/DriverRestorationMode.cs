namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// Specifies the package selection scope for a driver restoration operation.
/// </summary>
public enum DriverRestorationMode
{
    All = 0,
    Selected = 1,
    ByCategory = 2,
    ByDevice = 3
}
