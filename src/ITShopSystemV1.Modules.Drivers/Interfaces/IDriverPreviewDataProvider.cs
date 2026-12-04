using ITShopSystemV1.Modules.Drivers.Models;

namespace ITShopSystemV1.Modules.Drivers.Interfaces;

/// <summary>
/// Provides clearly marked design-time / Phase 2 UI preview items for testing DataGrid layout and filters.
/// Does NOT perform real Windows or DriverStore scanning.
/// </summary>
public interface IDriverPreviewDataProvider
{
    IReadOnlyList<DriverPackageItem> GetPreviewDriverPackages();
}
