using System.IO;
using ITShopSystemV1.Infrastructure.Windows;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class OfflineRegistryHiveReaderTests
{
    [Fact]
    public void ReadSoftwareCurrentVersion_ExtractsAllMetadataFromValidRegfHiveReadOnly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"itshop-regf-{Guid.NewGuid():N}");
        var hivePath = Path.Combine(tempDir, "SOFTWARE");

        try
        {
            SyntheticRegistryHiveBuilder.WriteSoftwareHive(hivePath, new Dictionary<string, object>
            {
                ["ProductName"] = "Windows 10 Pro",
                ["EditionID"] = "Professional",
                ["DisplayVersion"] = "23H2",
                ["CurrentBuildNumber"] = "22631",
                ["UBR"] = 4460u,
                ["CurrentMajorVersionNumber"] = 10u,
                ["CurrentMinorVersionNumber"] = 0u,
                ["InstallationType"] = "Client"
            });

            var reader = new OfflineRegistryHiveReader();
            var metadata = reader.ReadSoftwareCurrentVersion(hivePath);

            Assert.True(metadata.HiveParsed);
            Assert.Equal("Windows 10 Pro", metadata.ProductName);
            Assert.Equal("Professional", metadata.EditionId);
            Assert.Equal("23H2", metadata.DisplayVersion);
            Assert.Equal("22631", metadata.CurrentBuildNumber);
            Assert.Equal(4460u, metadata.UpdateBuildRevision);
            Assert.Equal(10u, metadata.MajorVersion);
            Assert.Equal(0u, metadata.MinorVersion);
            Assert.Equal("Client", metadata.InstallationType);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ReadSoftwareCurrentVersion_HandlesMissingOrCorruptHiveGracefully()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"itshop-regf-bad-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var badHivePath = Path.Combine(tempDir, "SOFTWARE");

        try
        {
            File.WriteAllBytes(badHivePath, new byte[5000]);
            var reader = new OfflineRegistryHiveReader();

            var corruptResult = reader.ReadSoftwareCurrentVersion(badHivePath);
            Assert.False(corruptResult.HiveParsed);
            Assert.Contains("regf", corruptResult.ErrorMessage, StringComparison.OrdinalIgnoreCase);

            var missingResult = reader.ReadSoftwareCurrentVersion(Path.Combine(tempDir, "MISSING"));
            Assert.False(missingResult.HiveParsed);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
