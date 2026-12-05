namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Read-only Windows version metadata extracted from an offline SOFTWARE hive.
/// </summary>
public sealed record OfflineWindowsRegistryMetadata
{
    public bool HiveParsed { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string EditionId { get; init; } = string.Empty;
    public string DisplayVersion { get; init; } = string.Empty;
    public string ReleaseId { get; init; } = string.Empty;
    public string CurrentBuildNumber { get; init; } = string.Empty;
    public uint? UpdateBuildRevision { get; init; }
    public uint? MajorVersion { get; init; }
    public uint? MinorVersion { get; init; }
    public string CurrentVersion { get; init; } = string.Empty;
    public string InstallationType { get; init; } = string.Empty;
    public string PathName { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
}

/// <summary>
/// Reads metadata from offline Windows registry hives strictly read-only without loading hives into the live registry.
/// </summary>
public interface IOfflineRegistryReader
{
    OfflineWindowsRegistryMetadata ReadSoftwareCurrentVersion(
        string softwareHivePath,
        CancellationToken cancellationToken = default);
}
