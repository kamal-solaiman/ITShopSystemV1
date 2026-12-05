namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Recorded file checksum and size metadata for an extracted driver package file.
/// </summary>
public sealed record ExtractedFileHashInfo
{
    public required string RelativePath { get; init; }
    public long SizeBytes { get; init; }
    public string Sha256 { get; init; } = string.Empty;
}
