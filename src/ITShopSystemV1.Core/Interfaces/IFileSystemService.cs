namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Abstraction over file system probing and safe directory operations with long-path awareness.
/// </summary>
public interface IFileSystemService
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    string NormalizeLongPath(string path);
    void EnsureDirectoryExists(string path);
    bool IsDirectoryWritable(string path);
}
