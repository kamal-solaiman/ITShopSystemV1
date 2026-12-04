namespace ITShopSystemV1.Modules.Drivers.Models;

/// <summary>
/// UI model describing a detected or manually chosen Windows installation target.
/// </summary>
public sealed record WindowsInstallationItem
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string WindowsEdition { get; init; } = "Pending Detection (Phase 3)";
    public string Version { get; init; } = "—";
    public string Build { get; init; } = "—";
    public string Architecture { get; init; } = "—";
    public string Partition { get; init; } = "—";
    public string WindowsPath { get; init; } = "—";
    public bool IsCurrentWindows { get; init; }
    public bool IsManualSelection { get; init; }
}
