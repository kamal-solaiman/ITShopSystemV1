using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Services;

/// <summary>
/// Read-only catalog of discovered application modules ordered for display.
/// </summary>
public sealed class ModuleCatalog : IModuleCatalog
{
    public ModuleCatalog(IEnumerable<IApplicationModule> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        Modules = modules
            .Select(m => m.Descriptor)
            .Where(d => d.IsEnabled)
            .OrderBy(d => d.DisplayOrder)
            .ThenBy(d => d.Title, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<ModuleDescriptor> Modules { get; }
}
