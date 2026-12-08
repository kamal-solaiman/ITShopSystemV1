using ITShopSystemV1.App.Navigation;
using ITShopSystemV1.App.ViewModels;
using ITShopSystemV1.App.Views;
using ITShopSystemV1.Core.Common;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure;
using ITShopSystemV1.Modules.Drivers;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace ITShopSystemV1.App;

/// <summary>
/// Modular composition root configuring DI services, modules, and navigation routes.
/// </summary>
public static class AppBootstrapper
{
    public static IReadOnlyList<IApplicationModule> CreateDefaultModules() =>
    [
        new DriversModule()
    ];

    public static IServiceCollection ConfigureServices(
        IServiceCollection services,
        ILogger serilogLogger,
        string logDirectory,
        IEnumerable<IApplicationModule>? modules = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serilogLogger);

        services.AddInfrastructureServices(serilogLogger, logDirectory);

        // Shell navigation & multi-window infrastructure
        services.AddSingleton<INavigationRegistry, NavigationRegistry>();
        services.AddSingleton<IViewFactory, WpfViewFactory>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IWindowService, WindowService>();

        // Shell views & ViewModels
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<MainWindow>();
        services.AddTransient<HomeViewModel>();
        services.AddTransient<HomeView>();

        // Register independent modules
        var moduleList = (modules ?? CreateDefaultModules()).ToArray();
        foreach (var module in moduleList)
        {
            if (!module.Descriptor.IsEnabled)
            {
                continue;
            }

            services.AddSingleton<IApplicationModule>(module);
            module.RegisterServices(services);
        }

        return services;
    }

    public static void InitializeNavigation(IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);

        var registry = serviceProvider.GetRequiredService<INavigationRegistry>();

        registry.RegisterRoute(
            routeKey: AppConstants.HomeRouteKey,
            viewModelType: typeof(HomeViewModel),
            viewType: typeof(HomeView),
            navigationItem: new NavigationItem
            {
                RouteKey = AppConstants.HomeRouteKey,
                Title = "Home",
                Subtitle = "System Identity, Storage, BitLocker & Modules",
                DisplayOrder = 0,
                SupportsStandaloneWindow = false,
                IsModuleEntry = false
            });

        var modules = serviceProvider.GetServices<IApplicationModule>()
            .Where(m => m.Descriptor.IsEnabled)
            .OrderBy(m => m.Descriptor.DisplayOrder);

        foreach (var module in modules)
        {
            module.RegisterNavigation(registry);
        }

        if (serviceProvider.GetRequiredService<INavigationService>() is NavigationService navService)
        {
            navService.RefreshNavigationItems();
        }
    }
}
