using ITShopSystemV1.Core.Models;
using Microsoft.Extensions.DependencyInjection;

namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Contract implemented by every independent functional module in ITShopSystemV1.
/// Allows dynamic registration of services and navigation routes without modifying MainWindow.
/// </summary>
public interface IApplicationModule
{
    ModuleDescriptor Descriptor { get; }

    /// <summary>
    /// Registers module-specific ViewModels, services, and engines into the DI container.
    /// </summary>
    void RegisterServices(IServiceCollection services);

    /// <summary>
    /// Registers module routes, ViewModel-to-View mappings, and navigation entries.
    /// </summary>
    void RegisterNavigation(INavigationRegistry registry);
}
