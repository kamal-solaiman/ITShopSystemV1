using System.IO;
using ITShopSystemV1.App;
using ITShopSystemV1.App.ViewModels;
using ITShopSystemV1.Core.Common;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Modules.Drivers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Serilog;
using Xunit;

namespace ITShopSystemV1.Core.Tests;

public sealed class ModuleExtensibilityTests
{
    private sealed class StubViewFactory : IViewFactory
    {
        public object CreateView(Type viewType, object viewModel) => (viewType, viewModel);
    }

    private sealed class SampleFutureViewModel;
    private sealed class SampleFutureView;

    private sealed class SampleFutureModule : IApplicationModule
    {
        public ModuleDescriptor Descriptor { get; } = new()
        {
            Id = "ITShopSystemV1.Modules.SampleFuture",
            Title = "Diagnostics",
            RouteKey = "diagnostics",
            Subtitle = "Future test module",
            DisplayOrder = 20
        };

        public void RegisterServices(IServiceCollection services)
        {
            services.AddTransient<SampleFutureViewModel>();
        }

        public void RegisterNavigation(INavigationRegistry registry)
        {
            registry.RegisterRoute(
                Descriptor.RouteKey,
                typeof(SampleFutureViewModel),
                typeof(SampleFutureView),
                new NavigationItem
                {
                    RouteKey = Descriptor.RouteKey,
                    Title = Descriptor.Title,
                    Subtitle = Descriptor.Subtitle,
                    DisplayOrder = Descriptor.DisplayOrder,
                    IsModuleEntry = true
                });
        }
    }

    [Fact]
    public async Task AppBootstrapper_SupportsAddingNewModules_WithoutModifyingShell()
    {
        var services = new ServiceCollection();
        var logger = new LoggerConfiguration().CreateLogger();

        IApplicationModule[] modules =
        [
            new DriversModule(),
            new SampleFutureModule()
        ];

        AppBootstrapper.ConfigureServices(services, logger, Path.GetTempPath(), modules);
        services.Replace(ServiceDescriptor.Singleton<IViewFactory, StubViewFactory>());

        using var provider = services.BuildServiceProvider();
        AppBootstrapper.InitializeNavigation(provider);

        var catalog = provider.GetRequiredService<IModuleCatalog>();
        Assert.Equal(2, catalog.Modules.Count);
        Assert.Equal("drivers", catalog.Modules[0].RouteKey);
        Assert.Equal("diagnostics", catalog.Modules[1].RouteKey);

        var navService = provider.GetRequiredService<INavigationService>();
        Assert.Equal(3, navService.NavigationItems.Count); // home + drivers + diagnostics

        Assert.True(await navService.NavigateToAsync(AppConstants.HomeRouteKey));
        Assert.True(await navService.NavigateToAsync(AppConstants.DriversRouteKey));
        Assert.True(await navService.NavigateToAsync("diagnostics"));
        Assert.IsType<SampleFutureViewModel>(navService.CurrentViewModel);
    }

    [Fact]
    public void AppBootstrapper_ResolvesAllShellAndModuleServicesWithoutMissingRegistrations()
    {
        var services = new ServiceCollection();
        var logger = new LoggerConfiguration().CreateLogger();

        AppBootstrapper.ConfigureServices(services, logger, Path.GetTempPath());

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        Assert.NotNull(provider.GetRequiredService<MainWindowViewModel>());
        Assert.NotNull(provider.GetRequiredService<HomeViewModel>());
        Assert.NotNull(provider.GetRequiredService<ISystemHardwareInfoService>());
        Assert.NotNull(provider.GetRequiredService<IStorageDiscoveryService>());
        Assert.NotNull(provider.GetRequiredService<IWindowsDetectionService>());
        Assert.NotNull(provider.GetRequiredService<IDriverScanningService>());
        Assert.NotNull(provider.GetRequiredService<IDriverExtractionService>());
        Assert.NotNull(provider.GetRequiredService<IDriverRestorationService>());
        Assert.NotNull(provider.GetRequiredService<ITShopSystemV1.Modules.Drivers.ViewModels.DriversWorkspaceViewModel>());
    }
}
