namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Aggregated outcome of storage discovery, current OS detection, and offline Windows inspection.
/// </summary>
public sealed record WindowsDetectionResult
{
    public WindowsInstallation? CurrentInstallation { get; init; }
    public IReadOnlyList<WindowsInstallation> OfflineInstallations { get; init; } = Array.Empty<WindowsInstallation>();
    public StorageDiscoveryResult Storage { get; init; } = new();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
    public bool WasCancelled { get; init; }
}
