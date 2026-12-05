namespace ITShopSystemV1.Modules.Drivers.Models;

/// <summary>
/// UI model describing a detected or manually chosen Windows installation target.
/// </summary>
public sealed record WindowsInstallationItem
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string WindowsEdition { get; init; } = "Pending Detection";
    public string Version { get; init; } = "Not Detected";
    public string Build { get; init; } = "Not Detected";
    public string Architecture { get; init; } = "Not Detected";
    public string Partition { get; init; } = "Not Detected";
    public string WindowsPath { get; init; } = "Not Detected";
    public bool IsCurrentWindows { get; init; }
    public bool IsManualSelection { get; init; }

    public override string ToString() => DisplayName;
}
