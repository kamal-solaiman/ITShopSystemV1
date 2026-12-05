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
/// Read-only mapping of published INF names (e.g. oem12.inf) to DriverStore package folder names from offline SYSTEM hive.
/// </summary>
public sealed record OfflineDriverDatabaseResult
{
    public bool HiveParsed { get; init; }
    public IReadOnlyDictionary<string, string> PublishedInfToPackageFolder { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public string ErrorMessage { get; init; } = string.Empty;
}

/// <summary>
/// Read-only hardware/machine identity metadata extracted from an offline SYSTEM hive.
/// </summary>
public sealed record OfflineMachineIdentityResult
{
    public bool HiveParsed { get; init; }
    public string SystemManufacturer { get; init; } = string.Empty;
    public string SystemProductName { get; init; } = string.Empty;
    public string BaseBoardManufacturer { get; init; } = string.Empty;
    public string BaseBoardProduct { get; init; } = string.Empty;
    public string ComputerName { get; init; } = string.Empty;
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

    OfflineDriverDatabaseResult ReadSystemDriverInfMappings(
        string systemHivePath,
        CancellationToken cancellationToken = default);

    OfflineMachineIdentityResult ReadSystemMachineIdentity(
        string systemHivePath,
        CancellationToken cancellationToken = default);
}
