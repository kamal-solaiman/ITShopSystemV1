using System.IO;
using ITShopSystemV1.App;
using ITShopSystemV1.App.ViewModels;
using ITShopSystemV1.Core.Common;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Modules.Drivers.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Serilog;
using Xunit;

namespace ITShopSystemV1.Core.Tests;

public sealed class MainWindowViewModelTests
{
    private sealed class StubViewFactory : IViewFactory
    {
        public object CreateView(Type viewType, object viewModel) => (viewType, viewModel);
    }

    private sealed class RecordingWindowService : IWindowService
    {
        public List<string> OpenedRoutes { get; } = [];
        public int OpenSecondaryWindowCount => OpenedRoutes.Count;

        public Task<bool> OpenModuleWindowAsync(
            string routeKey,
            object? parameter = null,
            CancellationToken cancellationToken = default)
        {
            OpenedRoutes.Add(routeKey);
            return Task.FromResult(true);
        }

        public void CloseAllSecondaryWindows() => OpenedRoutes.Clear();
    }

    [Fact]
    public async Task MainWindowViewModel_CanNavigateToDrivers_AndOpenStandaloneDriversWindow()
    {
        var services = new ServiceCollection();
        var logger = new LoggerConfiguration().CreateLogger();
        var recordingWindowService = new RecordingWindowService();

        AppBootstrapper.ConfigureServices(services, logger, Path.GetTempPath());
        services.Replace(ServiceDescriptor.Singleton<IViewFactory, StubViewFactory>());
        services.Replace(ServiceDescriptor.Singleton<IWindowService>(recordingWindowService));

        using var provider = services.BuildServiceProvider();
        AppBootstrapper.InitializeNavigation(provider);

        var mainVm = provider.GetRequiredService<MainWindowViewModel>();

        await mainVm.NavigateCommand.ExecuteAsync(AppConstants.HomeRouteKey);
        Assert.Equal("Home", mainVm.ActiveSectionTitle);
        Assert.False(mainVm.CanOpenActiveInNewWindow);

        await mainVm.NavigateCommand.ExecuteAsync(AppConstants.DriversRouteKey);
        Assert.Equal("Drivers", mainVm.ActiveSectionTitle);
        Assert.True(mainVm.CanOpenActiveInNewWindow);
        Assert.IsType<DriversWorkspaceViewModel>(mainVm.NavigationService.CurrentViewModel);

        await mainVm.OpenActiveStandaloneWindowCommand.ExecuteAsync();
        await mainVm.OpenModuleWindowCommand.ExecuteAsync(AppConstants.DriversRouteKey);

        Assert.Equal([AppConstants.DriversRouteKey, AppConstants.DriversRouteKey], recordingWindowService.OpenedRoutes);

        await mainVm.GoBackCommand.ExecuteAsync();
        Assert.Equal(AppConstants.HomeRouteKey, mainVm.NavigationService.CurrentRouteKey);
    }
}
