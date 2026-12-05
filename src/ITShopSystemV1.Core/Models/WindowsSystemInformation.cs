namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Read-only metadata extracted for a live or offline Windows installation.
/// </summary>
public sealed record WindowsSystemInformation
{
    public string Edition { get; init; } = "Unavailable";
    public string ProductName { get; init; } = "Unavailable";
    public string DisplayVersion { get; init; } = "Unavailable";
    public string Version { get; init; } = "Unavailable";
    public string BuildNumber { get; init; } = "Unavailable";
    public string Architecture { get; init; } = "Unavailable";
    public string SystemDrive { get; init; } = "Unavailable";
    public string WindowsDirectory { get; init; } = "Unavailable";
    public string SystemDirectory { get; init; } = "Unavailable";
    public string InstallationPath { get; init; } = "Unavailable";
    public string InstallationType { get; init; } = string.Empty;
    public bool IsWinPE { get; init; }
}
