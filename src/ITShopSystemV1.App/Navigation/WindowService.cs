using System.Windows;
using ITShopSystemV1.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace ITShopSystemV1.App.Navigation;

/// <summary>
/// Opens and tracks standalone module windows for multi-window desktop workflows.
/// </summary>
public sealed class WindowService : IWindowService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly INavigationRegistry _registry;
    private readonly IAppLogger _logger;
    private readonly List<Window> _openWindows = [];

    public WindowService(
        IServiceProvider serviceProvider,
        INavigationRegistry registry,
        IAppLogger logger)
    {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public int OpenSecondaryWindowCount => _openWindows.Count;

    public async Task<bool> OpenModuleWindowAsync(
        string routeKey,
        object? parameter = null,
        CancellationToken cancellationToken = default)
    {
        if (!_registry.TryGetRoute(routeKey, out var route) || route is null)
        {
            _logger.Warning("Cannot open standalone window: route '{RouteKey}' is not registered.", routeKey);
            return false;
        }

        if (route.StandaloneWindowType is null)
        {
            _logger.Warning("Route '{RouteKey}' does not define a standalone window.", routeKey);
            return false;
        }

        var viewModel = _serviceProvider.GetService(route.ViewModelType)
            ?? ActivatorUtilities.CreateInstance(_serviceProvider, route.ViewModelType);

        var windowInstance = _serviceProvider.GetService(route.StandaloneWindowType)
            ?? ActivatorUtilities.CreateInstance(_serviceProvider, route.StandaloneWindowType);

        if (windowInstance is not Window window)
        {
            _logger.Error("Registered StandaloneWindowType '{WindowType}' does not inherit from Window.", route.StandaloneWindowType.Name);
            return false;
        }

        window.DataContext = viewModel;
        _openWindows.Add(window);

        window.Closed += async (_, _) =>
        {
            _openWindows.Remove(window);
            if (viewModel is INavigableViewModel navigable)
            {
                try
                {
                    await navigable.OnNavigatedFromAsync();
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Error during window teardown for route '{RouteKey}'.", route.RouteKey);
                }
            }
        };

        window.Show();

        if (viewModel is INavigableViewModel navigableViewModel)
        {
            await navigableViewModel.OnNavigatedToAsync(parameter, cancellationToken);
        }

        _logger.Information("Opened standalone window '{WindowType}' for route '{RouteKey}'.", window.GetType().Name, route.RouteKey);
        return true;
    }

    public void CloseAllSecondaryWindows()
    {
        foreach (var window in _openWindows.ToArray())
        {
            try
            {
                window.Close();
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to close secondary window '{WindowType}'.", window.GetType().Name);
            }
        }
    }
}
