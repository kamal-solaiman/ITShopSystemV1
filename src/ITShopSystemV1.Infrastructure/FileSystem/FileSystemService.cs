using ITShopSystemV1.Core.Interfaces;

namespace ITShopSystemV1.Infrastructure.FileSystem;

/// <summary>
/// Long-path aware file system helper service.
/// </summary>
public sealed class FileSystemService : IFileSystemService
{
    private const string ExtendedPathPrefix = @"\\?\";
    private const string ExtendedUncPrefix = @"\\?\UNC\";

    public bool FileExists(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return File.Exists(NormalizeLongPath(path));
    }

    public bool DirectoryExists(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return Directory.Exists(NormalizeLongPath(path));
    }

    public string NormalizeLongPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        if (path.StartsWith(ExtendedPathPrefix, StringComparison.Ordinal))
        {
            return path;
        }

        var fullPath = Path.GetFullPath(path);

        if (!OperatingSystem.IsWindows() || fullPath.Length < 240)
        {
            return fullPath;
        }

        if (fullPath.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return string.Concat(ExtendedUncPrefix, fullPath.AsSpan(2));
        }

        return string.Concat(ExtendedPathPrefix, fullPath);
    }

    public void EnsureDirectoryExists(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Directory.CreateDirectory(NormalizeLongPath(path));
    }

    public bool IsDirectoryWritable(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var normalized = NormalizeLongPath(path);
            Directory.CreateDirectory(normalized);
            var probe = Path.Combine(normalized, $".probe-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
