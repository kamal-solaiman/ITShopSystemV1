using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Infrastructure.Drivers;

public sealed record DriverInstallCommandOutcome
{
    public DriverPackageRestorationStatus Status { get; init; } = DriverPackageRestorationStatus.Failed;
    public string Method { get; init; } = string.Empty;
    public int? ExitCode { get; init; }
    public string OutputText { get; init; } = string.Empty;
    public string ErrorText { get; init; } = string.Empty;
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Executes supported Windows package-level driver installation / servicing workflows
/// (PnPUtil for live OS; DISM /Image:... /Add-Driver for offline Windows).
/// </summary>
public interface IDriverInstallCommandExecutor
{
    Task<DriverInstallCommandOutcome> InstallOnlinePackageAsync(
        string infPath,
        CancellationToken cancellationToken = default);

    Task<DriverInstallCommandOutcome> AddOfflinePackageAsync(
        string offlineImageRoot,
        string infPath,
        CancellationToken cancellationToken = default);
}
