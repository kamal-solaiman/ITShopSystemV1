using ITShopSystemV1.Core.Common;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Core.Mvvm;

namespace ITShopSystemV1.App.ViewModels;

/// <summary>
/// Application hub ViewModel presenting registered modules and host environment readiness.
/// </summary>
public sealed class HomeViewModel : ObservableObject, INavigableViewModel
{
    private readonly INavigationService _navigationService;
    private readonly IWindowService _windowService;
    private readonly IAppLogger _logger;

    public HomeViewModel(
        IModuleCatalog moduleCatalog,
        IEnvironmentInfoService environmentInfoService,
        INavigationService navigationService,
        IWindowService windowService,
        IAppLogger logger)
    {
        ArgumentNullException.ThrowIfNull(moduleCatalog);
        ArgumentNullException.ThrowIfNull(environmentInfoService);
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
        _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        Modules = moduleCatalog.Modules;
        Environment = environmentInfoService.GetCurrentEnvironment();

        NavigateToModuleCommand = new AsyncRelayCommand(
            async (param, ct) =>
            {
                if (param is string routeKey && !string.IsNullOrWhiteSpace(routeKey))
                {
                    await _navigationService.NavigateToAsync(routeKey, null, ct);
                }
            },
            onException: ex => _logger.Error(ex, "Failed to navigate to module."));

        OpenModuleWindowCommand = new AsyncRelayCommand(
            async (param, ct) =>
            {
                if (param is string routeKey && !string.IsNullOrWhiteSpace(routeKey))
                {
                    await _windowService.OpenModuleWindowAsync(routeKey, null, ct);
                }
            },
            onException: ex => _logger.Error(ex, "Failed to open module window."));
    }

    public string ApplicationName => AppConstants.ApplicationName;
    public IReadOnlyList<ModuleDescriptor> Modules { get; }
    public EnvironmentInfo Environment { get; }

    public AsyncRelayCommand NavigateToModuleCommand { get; }
    public AsyncRelayCommand OpenModuleWindowCommand { get; }

    public Task OnNavigatedToAsync(object? parameter = null, CancellationToken cancellationToken = default)
    {
        _logger.Debug("Home hub viewed ({ModuleCount} registered module(s)).", Modules.Count);
        return Task.CompletedTask;
    }

    public Task OnNavigatedFromAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
