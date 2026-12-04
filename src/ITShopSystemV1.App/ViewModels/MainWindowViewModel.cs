using System.Collections.ObjectModel;
using ITShopSystemV1.Core.Common;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Core.Mvvm;

namespace ITShopSystemV1.App.ViewModels;

/// <summary>
/// Shell ViewModel governing application-level navigation, window orchestration, and host status.
/// Completely decoupled from individual feature modules.
/// </summary>
public sealed class MainWindowViewModel : ObservableObject
{
    private readonly IWindowService _windowService;
    private readonly IAppLogger _logger;
    private string _activeSectionTitle = "Dashboard";
    private string _activeSectionSubtitle = AppConstants.ApplicationSubtitle;
    private bool _canOpenActiveInNewWindow;

    public MainWindowViewModel(
        INavigationService navigationService,
        IWindowService windowService,
        IEnvironmentInfoService environmentInfoService,
        IAppLogger logger)
    {
        NavigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
        _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        ArgumentNullException.ThrowIfNull(environmentInfoService);

        EnvironmentInfo = environmentInfoService.GetCurrentEnvironment();

        NavigateCommand = new AsyncRelayCommand(
            async (param, ct) =>
            {
                if (param is string routeKey && !string.IsNullOrWhiteSpace(routeKey))
                {
                    await NavigationService.NavigateToAsync(routeKey, null, ct);
                }
            },
            onException: ex => _logger.Error(ex, "Unhandled navigation error."));

        GoBackCommand = new AsyncRelayCommand(
            ct => NavigationService.GoBackAsync(ct),
            () => NavigationService.CanGoBack,
            ex => _logger.Error(ex, "Unhandled back-navigation error."));

        OpenActiveStandaloneWindowCommand = new AsyncRelayCommand(
            async (_, ct) =>
            {
                if (!string.IsNullOrWhiteSpace(NavigationService.CurrentRouteKey))
                {
                    await _windowService.OpenModuleWindowAsync(NavigationService.CurrentRouteKey, null, ct);
                }
            },
            _ => CanOpenActiveInNewWindow,
            ex => _logger.Error(ex, "Failed to open standalone module window."));

        OpenModuleWindowCommand = new AsyncRelayCommand(
            async (param, ct) =>
            {
                if (param is string routeKey && !string.IsNullOrWhiteSpace(routeKey))
                {
                    await _windowService.OpenModuleWindowAsync(routeKey, null, ct);
                }
            },
            onException: ex => _logger.Error(ex, "Failed to open standalone module window."));

        NavigationService.Navigated += OnNavigated;
    }

    public INavigationService NavigationService { get; }
    public EnvironmentInfo EnvironmentInfo { get; }

    public string ApplicationTitle => AppConstants.ApplicationName;
    public string ApplicationSubtitle => AppConstants.ApplicationSubtitle;
    public ObservableCollection<NavigationItem> NavigationItems => NavigationService.NavigationItems;

    public string ActiveSectionTitle
    {
        get => _activeSectionTitle;
        private set => SetProperty(ref _activeSectionTitle, value);
    }

    public string ActiveSectionSubtitle
    {
        get => _activeSectionSubtitle;
        private set => SetProperty(ref _activeSectionSubtitle, value);
    }

    public bool CanOpenActiveInNewWindow
    {
        get => _canOpenActiveInNewWindow;
        private set
        {
            if (SetProperty(ref _canOpenActiveInNewWindow, value))
            {
                OpenActiveStandaloneWindowCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string EnvironmentBadgeText => EnvironmentInfo.IsWinPE
        ? "WinPE Mode"
        : $"{EnvironmentInfo.Mode} ({EnvironmentInfo.Architecture})";

    public string ElevationBadgeText => EnvironmentInfo.IsElevated
        ? "Administrator"
        : "Standard User";

    public AsyncRelayCommand NavigateCommand { get; }
    public AsyncRelayCommand GoBackCommand { get; }
    public AsyncRelayCommand OpenActiveStandaloneWindowCommand { get; }
    public AsyncRelayCommand OpenModuleWindowCommand { get; }

    private void OnNavigated(object? sender, NavigationEventArgs e)
    {
        var activeItem = NavigationItems.FirstOrDefault(
            item => string.Equals(item.RouteKey, e.RouteKey, StringComparison.OrdinalIgnoreCase));

        if (activeItem is not null)
        {
            ActiveSectionTitle = activeItem.Title;
            ActiveSectionSubtitle = string.IsNullOrWhiteSpace(activeItem.Subtitle)
                ? AppConstants.ApplicationSubtitle
                : activeItem.Subtitle;
            CanOpenActiveInNewWindow = activeItem.SupportsStandaloneWindow;
        }
        else
        {
            ActiveSectionTitle = AppConstants.ApplicationName;
            ActiveSectionSubtitle = AppConstants.ApplicationSubtitle;
            CanOpenActiveInNewWindow = false;
        }

        GoBackCommand.RaiseCanExecuteChanged();
    }
}
