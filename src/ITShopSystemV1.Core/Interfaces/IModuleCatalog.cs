using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Holds metadata for all registered modules in the application.
/// </summary>
public interface IModuleCatalog
{
    IReadOnlyList<ModuleDescriptor> Modules { get; }
}
