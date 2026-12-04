namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Optional lifecycle contract for ViewModels participating in navigation transitions.
/// </summary>
public interface INavigableViewModel
{
    Task OnNavigatedToAsync(object? parameter = null, CancellationToken cancellationToken = default);
    Task OnNavigatedFromAsync(CancellationToken cancellationToken = default);
}
