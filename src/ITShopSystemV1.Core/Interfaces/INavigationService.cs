using System.Collections.ObjectModel;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Manages navigation between application views and registered modules.
/// </summary>
public interface INavigationService
{
    object? CurrentView { get; }
    object? CurrentViewModel { get; }
    string? CurrentRouteKey { get; }
    bool CanGoBack { get; }

    ObservableCollection<NavigationItem> NavigationItems { get; }

    event EventHandler<NavigationEventArgs>? Navigated;

    Task<bool> NavigateToAsync(string routeKey, object? parameter = null, CancellationToken cancellationToken = default);
    Task<bool> GoBackAsync(CancellationToken cancellationToken = default);
}

public sealed class NavigationEventArgs : EventArgs
{
    public required string RouteKey { get; init; }
    public required object ViewModel { get; init; }
    public object? Parameter { get; init; }
}
