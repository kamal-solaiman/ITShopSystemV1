namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Live OS snapshot read from Windows APIs and the live registry.
/// </summary>
public sealed record CurrentWindowsSnapshot
{
    public bool IsSupportedPlatform { get; init; }
    public string WindowsDirectory { get; init; } = string.Empty;
    public string SystemDirectory { get; init; } = string.Empty;
    public string SystemDrive { get; init; } = string.Empty;
    public string ProductName { get; init; } = string.Empty;
    public string EditionId { get; init; } = string.Empty;
    public string DisplayVersion { get; init; } = string.Empty;
    public string ReleaseId { get; init; } = string.Empty;
    public string CurrentBuildNumber { get; init; } = string.Empty;
    public uint? UpdateBuildRevision { get; init; }
    public uint? MajorVersion { get; init; }
    public uint? MinorVersion { get; init; }
    public string CurrentVersion { get; init; } = string.Empty;
    public string Architecture { get; init; } = string.Empty;
    public string InstallationType { get; init; } = string.Empty;
    public bool IsWinPE { get; init; }
}

/// <summary>
/// Reads live Windows OS metadata from registry and OS APIs.
/// </summary>
public interface ICurrentWindowsRegistryReader
{
    CurrentWindowsSnapshot ReadCurrentWindows();
}
