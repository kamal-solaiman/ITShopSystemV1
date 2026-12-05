using ITShopSystemV1.Core.Common;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Modules.Drivers.Interfaces;
using ITShopSystemV1.Modules.Drivers.Services;
using ITShopSystemV1.Modules.Drivers.ViewModels;
using ITShopSystemV1.Modules.Drivers.Views;
using Microsoft.Extensions.DependencyInjection;

namespace ITShopSystemV1.Modules.Drivers;

/// <summary>
/// Self-contained module descriptor and registration entry point for Drivers Management.
/// </summary>
public sealed class DriversModule : IApplicationModule
{
    public ModuleDescriptor Descriptor { get; } = new()
    {
        Id = "ITShopSystemV1.Modules.Drivers",
        Title = "Drivers",
        RouteKey = AppConstants.DriversRouteKey,
        Subtitle = "Windows Driver Inspection, Extraction & Restoration",
        Description = "Detects live and offline Windows installations, parses DriverStore/INF packages, creates verified backups, and restores drivers safely.",
        IconGlyph = "\uE964",
        DisplayOrder = 10,
        SupportsStandaloneWindow = true,
        IsEnabled = true,
        Version = "1.0.0"
    };

    public void RegisterServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IFolderPickerService, WpfFolderPickerService>();
        services.AddSingleton<IFolderLauncherService, WindowsFolderLauncherService>();
        services.AddSingleton<ISaveFilePickerService, WpfSaveFilePickerService>();
        services.AddSingleton<IClipboardService, WpfClipboardService>();
        services.AddSingleton<IUserConfirmationService, WpfUserConfirmationService>();

        services.AddTransient<DriversWorkspaceViewModel>();
        services.AddTransient<DriversWorkspaceView>();
        services.AddTransient<DriversWindow>();
    }

    public void RegisterNavigation(INavigationRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.RegisterRoute(
            routeKey: Descriptor.RouteKey,
            viewModelType: typeof(DriversWorkspaceViewModel),
            viewType: typeof(DriversWorkspaceView),
            navigationItem: new NavigationItem
            {
                RouteKey = Descriptor.RouteKey,
                Title = Descriptor.Title,
                Subtitle = Descriptor.Subtitle,
                IconGlyph = Descriptor.IconGlyph,
                DisplayOrder = Descriptor.DisplayOrder,
                SupportsStandaloneWindow = Descriptor.SupportsStandaloneWindow,
                IsModuleEntry = true
            },
            standaloneWindowType: typeof(DriversWindow));
    }
}
