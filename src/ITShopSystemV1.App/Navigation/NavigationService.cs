using System.Collections.ObjectModel;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Core.Mvvm;
using Microsoft.Extensions.DependencyInjection;

namespace ITShopSystemV1.App.Navigation;

/// <summary>
/// Manages route-based navigation, back history, and ViewModel navigation lifecycle.
/// </summary>
public sealed class NavigationService : ObservableObject, INavigationService
{
    private sealed record NavigationHistoryEntry(string RouteKey, object? Parameter);

    private readonly IServiceProvider _serviceProvider;
    private readonly INavigationRegistry _registry;
    private readonly IViewFactory _viewFactory;
    private readonly IAppLogger _logger;
    private readonly Stack<NavigationHistoryEntry> _backStack = new();

    private object? _currentView;
    private object? _currentViewModel;
    private string? _currentRouteKey;
    private object? _currentParameter;

    public NavigationService(
        IServiceProvider serviceProvider,
        INavigationRegistry registry,
        IViewFactory viewFactory,
        IAppLogger logger)
    {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _viewFactory = viewFactory ?? throw new ArgumentNullException(nameof(viewFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        NavigationItems = new ObservableCollection<NavigationItem>();
        RefreshNavigationItems();
    }

    public object? CurrentView
    {
        get => _currentView;
        private set => SetProperty(ref _currentView, value);
    }

    public object? CurrentViewModel
    {
        get => _currentViewModel;
        private set => SetProperty(ref _currentViewModel, value);
    }

    public string? CurrentRouteKey
    {
        get => _currentRouteKey;
        private set => SetProperty(ref _currentRouteKey, value);
    }

    public bool CanGoBack => _backStack.Count > 0;

    public ObservableCollection<NavigationItem> NavigationItems { get; }

    public event EventHandler<NavigationEventArgs>? Navigated;

    public void RefreshNavigationItems()
    {
        NavigationItems.Clear();
        foreach (var route in _registry.GetAllRoutes())
        {
            route.NavigationItem.IsSelected = string.Equals(
                route.RouteKey,
                CurrentRouteKey,
                StringComparison.OrdinalIgnoreCase);

            NavigationItems.Add(route.NavigationItem);
        }
    }

    public Task<bool> NavigateToAsync(string routeKey, object? parameter = null, CancellationToken cancellationToken = default)
    {
        return NavigateInternalAsync(routeKey, parameter, recordHistory: true, cancellationToken);
    }

    public async Task<bool> GoBackAsync(CancellationToken cancellationToken = default)
    {
        if (_backStack.Count == 0)
        {
            return false;
        }

        var previous = _backStack.Pop();
        OnPropertyChanged(nameof(CanGoBack));
        return await NavigateInternalAsync(previous.RouteKey, previous.Parameter, recordHistory: false, cancellationToken);
    }

    private async Task<bool> NavigateInternalAsync(
        string routeKey,
        object? parameter,
        bool recordHistory,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(routeKey))
        {
            return false;
        }

        if (!_registry.TryGetRoute(routeKey, out var route) || route is null)
        {
            _logger.Warning("Navigation failed: route '{RouteKey}' is not registered.", routeKey);
            return false;
        }

        if (string.Equals(CurrentRouteKey, route.RouteKey, StringComparison.OrdinalIgnoreCase) &&
            Equals(_currentParameter, parameter))
        {
            return true;
        }

        if (CurrentViewModel is INavigableViewModel previousViewModel)
        {
            await previousViewModel.OnNavigatedFromAsync(cancellationToken);
        }

        if (recordHistory && !string.IsNullOrWhiteSpace(CurrentRouteKey))
        {
            _backStack.Push(new NavigationHistoryEntry(CurrentRouteKey, _currentParameter));
            OnPropertyChanged(nameof(CanGoBack));
        }

        var nextViewModel = _serviceProvider.GetService(route.ViewModelType)
            ?? ActivatorUtilities.CreateInstance(_serviceProvider, route.ViewModelType);

        var nextView = _viewFactory.CreateView(route.ViewType, nextViewModel);

        CurrentViewModel = nextViewModel;
        CurrentView = nextView;
        CurrentRouteKey = route.RouteKey;
        _currentParameter = parameter;

        UpdateSelectionState(route.RouteKey);

        if (nextViewModel is INavigableViewModel navigableViewModel)
        {
            await navigableViewModel.OnNavigatedToAsync(parameter, cancellationToken);
        }

        _logger.Information("Navigated to route '{RouteKey}' ({ViewModel}).", route.RouteKey, route.ViewModelType.Name);

        Navigated?.Invoke(this, new NavigationEventArgs
        {
            RouteKey = route.RouteKey,
            ViewModel = nextViewModel,
            Parameter = parameter
        });

        return true;
    }

    private void UpdateSelectionState(string activeRouteKey)
    {
        if (NavigationItems.Count == 0)
        {
            RefreshNavigationItems();
            return;
        }

        foreach (var item in NavigationItems)
        {
            item.IsSelected = string.Equals(item.RouteKey, activeRouteKey, StringComparison.OrdinalIgnoreCase);
        }
    }
}
