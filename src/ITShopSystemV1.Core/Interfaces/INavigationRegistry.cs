using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Registration entry describing how a route maps to its ViewModel, View, and optional standalone window.
/// </summary>
public sealed record NavigationRouteDefinition
{
    public required string RouteKey { get; init; }
    public required Type ViewModelType { get; init; }
    public required Type ViewType { get; init; }
    public Type? StandaloneWindowType { get; init; }
    public required NavigationItem NavigationItem { get; init; }
}

/// <summary>
/// Central registry populated by the App shell and independent modules during startup.
/// </summary>
public interface INavigationRegistry
{
    void RegisterRoute(
        string routeKey,
        Type viewModelType,
        Type viewType,
        NavigationItem navigationItem,
        Type? standaloneWindowType = null);

    bool TryGetRoute(string routeKey, out NavigationRouteDefinition? definition);

    IReadOnlyList<NavigationRouteDefinition> GetAllRoutes();
}
