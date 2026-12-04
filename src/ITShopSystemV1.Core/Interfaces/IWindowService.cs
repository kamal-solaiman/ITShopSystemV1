namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Manages opening and tracking standalone module windows in a multi-window desktop architecture.
/// </summary>
public interface IWindowService
{
    Task<bool> OpenModuleWindowAsync(string routeKey, object? parameter = null, CancellationToken cancellationToken = default);
    void CloseAllSecondaryWindows();
    int OpenSecondaryWindowCount { get; }
}
