using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Core.Mvvm;

namespace ITShopSystemV1.Modules.Drivers.ViewModels;

/// <summary>
/// Phase 1 module host ViewModel for the Drivers Management module.
/// Phase 2+ will integrate full Drivers UI, Windows detection, scanning, extraction, and reporting.
/// </summary>
public sealed class DriversWorkspaceViewModel : ObservableObject, INavigableViewModel
{
    private readonly IAppLogger _logger;
    private readonly IEnvironmentInfoService _environmentInfoService;
    private EnvironmentInfo? _environmentInfo;

    public DriversWorkspaceViewModel(
        IAppLogger logger,
        IEnvironmentInfoService environmentInfoService)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _environmentInfoService = environmentInfoService ?? throw new ArgumentNullException(nameof(environmentInfoService));
    }

    public string Title => "Drivers Management";
    public string Subtitle => "Module Shell Ready (Phase 1 Foundation)";

    public string RuntimeSummary => _environmentInfo is null
        ? "Pending environment check..."
        : $"{_environmentInfo.Mode} | {_environmentInfo.OperatingSystemDescription} ({_environmentInfo.Architecture}) | Elevated: {(_environmentInfo.IsElevated ? "Yes" : "No")}";

    public Task OnNavigatedToAsync(object? parameter = null, CancellationToken cancellationToken = default)
    {
        _environmentInfo = _environmentInfoService.GetCurrentEnvironment();
        OnPropertyChanged(nameof(RuntimeSummary));
        _logger.Information("Navigated to Drivers module shell in {Mode} mode.", _environmentInfo.Mode);
        return Task.CompletedTask;
    }

    public Task OnNavigatedFromAsync(CancellationToken cancellationToken = default)
    {
        _logger.Debug("Navigating away from Drivers module shell.");
        return Task.CompletedTask;
    }
}
