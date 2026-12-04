using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.App.Navigation;

/// <summary>
/// Thread-safe registry mapping route keys to ViewModels, Views, and optional standalone Windows.
/// </summary>
public sealed class NavigationRegistry : INavigationRegistry
{
    private readonly Dictionary<string, NavigationRouteDefinition> _routes = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _syncLock = new();

    public void RegisterRoute(
        string routeKey,
        Type viewModelType,
        Type viewType,
        NavigationItem navigationItem,
        Type? standaloneWindowType = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(routeKey);
        ArgumentNullException.ThrowIfNull(viewModelType);
        ArgumentNullException.ThrowIfNull(viewType);
        ArgumentNullException.ThrowIfNull(navigationItem);

        var definition = new NavigationRouteDefinition
        {
            RouteKey = routeKey,
            ViewModelType = viewModelType,
            ViewType = viewType,
            StandaloneWindowType = standaloneWindowType,
            NavigationItem = navigationItem
        };

        lock (_syncLock)
        {
            _routes[routeKey] = definition;
        }
    }

    public bool TryGetRoute(string routeKey, out NavigationRouteDefinition? definition)
    {
        if (string.IsNullOrWhiteSpace(routeKey))
        {
            definition = null;
            return false;
        }

        lock (_syncLock)
        {
            return _routes.TryGetValue(routeKey, out definition);
        }
    }

    public IReadOnlyList<NavigationRouteDefinition> GetAllRoutes()
    {
        lock (_syncLock)
        {
            return _routes.Values
                .OrderBy(r => r.NavigationItem.DisplayOrder)
                .ThenBy(r => r.NavigationItem.Title, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }
}
