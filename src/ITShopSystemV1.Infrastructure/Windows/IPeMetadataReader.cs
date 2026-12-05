namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Read-only PE/version metadata extracted from a Windows system binary without executing it.
/// </summary>
public sealed record PeBinaryMetadata
{
    public string Architecture { get; init; } = "Unavailable";
    public string ProductVersion { get; init; } = string.Empty;
    public string FileVersion { get; init; } = string.Empty;
}

/// <summary>
/// Reads PE headers and version resources strictly read-only without loading or executing binaries.
/// </summary>
public interface IPeMetadataReader
{
    PeBinaryMetadata ReadMetadata(string filePath);
}
