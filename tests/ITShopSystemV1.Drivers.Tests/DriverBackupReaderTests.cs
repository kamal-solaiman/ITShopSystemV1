using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure.Drivers;
using ITShopSystemV1.Infrastructure.Windows;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class DriverBackupReaderTests : IDisposable
{
    private readonly string _rootDir;

    public DriverBackupReaderTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), $"itshop-backup-reader-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_rootDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootDir))
        {
            Directory.Delete(_rootDir, recursive: true);
        }
    }

    private sealed class NullAppLogger : IAppLogger
    {
        public void Debug(string messageTemplate, params object?[] propertyValues) { }
        public void Information(string messageTemplate, params object?[] propertyValues) { }
        public void Warning(string messageTemplate, params object?[] propertyValues) { }
        public void Error(string messageTemplate, params object?[] propertyValues) { }
        public void Error(Exception? exception, string messageTemplate, params object?[] propertyValues) { }
        public void Fatal(Exception? exception, string messageTemplate, params object?[] propertyValues) { }
    }

    private sealed class StubSignatureInspector(string signature = "Signed (Catalog Verified)") : IDriverSignatureInspector
    {
        public string InspectSignature(string packageDirectory, string catalogFileName, IReadOnlyList<string> packageFiles, bool isOnlineTarget)
            => signature;
    }

    private sealed class StubPeMetadataReader(string arch = "x64") : IPeMetadataReader
    {
        public PeBinaryMetadata ReadMetadata(string filePath) => new() { Architecture = arch };
    }

    private DriverBackupReader CreateReader(string signature = "Signed (Catalog Verified)") =>
        new(
            new WindowsInfParser(),
            new DriverClassificationService(),
            new StubSignatureInspector(signature),
            new StubPeMetadataReader(),
            new NullAppLogger());

    private static string ComputeSha256(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private (string BackupRoot, string PackageDir) CreateSampleBackup(
        string computerModel = "Precision_5680",
        string manifestVerificationStatus = "Verified",
        bool includeCat = true,
        bool corruptFileAfterManifest = false)
    {
        var backupRoot = Path.Combine(_rootDir, computerModel);
        var backupInfoDir = Path.Combine(backupRoot, "Backup_Info");
        var packageRelativeDir = Path.Combine("01 - Display", "iigd_dch");
        var packageDir = Path.Combine(backupRoot, packageRelativeDir);

        Directory.CreateDirectory(backupInfoDir);
        Directory.CreateDirectory(packageDir);

        var infBytes = Encoding.UTF8.GetBytes("""
            [Version]
            Signature="$WINDOWS NT$"
            Class=Display
            ClassGUID={4d36e968-e325-11ce-bfc1-08002be10318}
            Provider=%Intel%
            DriverVer=01/18/2024,31.0.101.5186
            CatalogFile=iigd_dch.cat

            [Manufacturer]
            %Intel%=IntelGfx,NTamd64

            [IntelGfx.NTamd64]
            "Intel Iris Xe Graphics" = iigd_inst, PCI\VEN_8086&DEV_9A49

            [Strings]
            Intel="Intel Corporation"
            """);
        var sysBytes = Encoding.UTF8.GetBytes("MZ-fake-driver-binary");
        var catBytes = Encoding.UTF8.GetBytes("fake-cat-signature");

        File.WriteAllBytes(Path.Combine(packageDir, "iigd_dch.inf"), infBytes);
        File.WriteAllBytes(Path.Combine(packageDir, "igdkmd64.sys"), sysBytes);

        var hashes = new List<ExtractedFileHashInfo>
        {
            new() { RelativePath = "iigd_dch.inf", SizeBytes = infBytes.Length, Sha256 = ComputeSha256(infBytes) },
            new() { RelativePath = "igdkmd64.sys", SizeBytes = sysBytes.Length, Sha256 = ComputeSha256(sysBytes) }
        };

        if (includeCat)
        {
            File.WriteAllBytes(Path.Combine(packageDir, "iigd_dch.cat"), catBytes);
            hashes.Add(new ExtractedFileHashInfo
            {
                RelativePath = "iigd_dch.cat",
                SizeBytes = catBytes.Length,
                Sha256 = ComputeSha256(catBytes)
            });
        }

        var manifest = new DriverBackupManifest
        {
            SchemaVersion = "1.0",
            GeneratedUtc = new DateTimeOffset(2026, 11, 20, 14, 30, 0, TimeSpan.Zero),
            ComputerModel = computerModel,
            SourceWindowsPath = @"C:\Windows",
            IsOnlineSource = true,
            UniquePackagesCount = 1,
            AssociatedDevicesCount = 1,
            DuplicatePackagesAvoided = 0,
            CategoriesCount = 1,
            Categories = [new CategoryExtractionSummary { CategoryFolder = "01 - Display", PackageCount = 1 }],
            Packages =
            [
                new DriverBackupManifestPackage
                {
                    PackageId = "pkg-iigd",
                    PackageDirectory = packageRelativeDir,
                    Category = "Display",
                    CategoryFolder = "01 - Display",
                    Provider = "Intel Corporation",
                    OriginalInf = "iigd_dch.inf",
                    PublishedInf = "oem12.inf",
                    Version = "31.0.101.5186",
                    DriverClass = "Display",
                    ClassGuid = "{4d36e968-e325-11ce-bfc1-08002be10318}",
                    AssociatedHardwareIds = [@"PCI\VEN_8086&DEV_9A49"],
                    AssociatedDeviceDescriptions = ["Intel Iris Xe Graphics"],
                    Source = new DriverBackupManifestSource
                    {
                        PackageSource = "DriverStore",
                        SourcePath = @"C:\Windows\System32\DriverStore\FileRepository\iigd_dch.inf_amd64_test",
                        IsOnlineSource = true
                    },
                    Verification = new DriverBackupManifestVerification
                    {
                        Status = manifestVerificationStatus,
                        VerifiedInfPresent = true,
                        VerifiedCatPresent = includeCat,
                        VerifiedSysCount = 1,
                        Sha256Verified = true,
                        Message = "Verified"
                    },
                    FileHashes = hashes
                }
            ]
        };

        File.WriteAllText(
            Path.Combine(backupInfoDir, "Manifest.json"),
            JsonSerializer.Serialize(manifest));

        if (corruptFileAfterManifest)
        {
            File.WriteAllBytes(Path.Combine(packageDir, "igdkmd64.sys"), Encoding.UTF8.GetBytes("TAMPERED-BINARY"));
        }

        return (backupRoot, packageDir);
    }

    [Fact]
    public async Task ReadAndValidateAsync_ValidBackupWithManifestAndMatchingSha256_SucceedsAsVerified()
    {
        var (backupRoot, _) = CreateSampleBackup();
        var reader = CreateReader();

        var result = await reader.ReadAndValidateAsync(backupRoot, verifySha256: true);

        Assert.Equal(BackupValidationStatus.Valid, result.ValidationStatus);
        Assert.Equal("Precision_5680", result.ComputerModel);
        Assert.Equal(@"C:\Windows", result.SourceWindowsPath);
        Assert.True(result.IsOnlineSource);
        Assert.Equal(1, result.UniquePackagesCount);
        Assert.Equal(1, result.VerifiedPackagesCount);
        Assert.Single(result.Packages);

        var pkg = result.Packages[0];
        Assert.True(pkg.IsValidForRestoration);
        Assert.True(pkg.IsVerified);
        Assert.True(pkg.Sha256Verified);
        Assert.Equal(DriverPackageCategory.Display, pkg.Category);
        Assert.Equal("x64", pkg.Architecture);
        Assert.Contains(@"PCI\VEN_8086&DEV_9A49", pkg.AssociatedHardwareIds);
    }

    [Fact]
    public async Task ReadAndValidateAsync_TamperedFileFailsSha256AndMarksPackageUnverifiedAndInvalid()
    {
        var (backupRoot, _) = CreateSampleBackup(corruptFileAfterManifest: true);
        var reader = CreateReader();

        var result = await reader.ReadAndValidateAsync(backupRoot, verifySha256: true);

        Assert.NotEqual(BackupValidationStatus.Valid, result.ValidationStatus);
        Assert.Equal(0, result.VerifiedPackagesCount);
        var pkg = Assert.Single(result.Packages);
        Assert.False(pkg.Sha256Verified);
        Assert.False(pkg.IsVerified);
        Assert.False(pkg.IsValidForRestoration);
        Assert.Contains(pkg.ValidationErrors, e => e.Contains("SHA-256", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ReadAndValidateAsync_UnverifiedManifestStatus_NeverMarkedVerified()
    {
        var (backupRoot, _) = CreateSampleBackup(manifestVerificationStatus: "Incomplete");
        var reader = CreateReader();

        var result = await reader.ReadAndValidateAsync(backupRoot, verifySha256: true);

        Assert.Equal(BackupValidationStatus.ValidWithWarnings, result.ValidationStatus);
        Assert.Equal(0, result.VerifiedPackagesCount);
        var pkg = Assert.Single(result.Packages);
        Assert.False(pkg.IsVerified);
    }

    [Fact]
    public async Task ReadAndValidateAsync_MissingManifest_UsesUnverifiedSafeFallbackDiscovery()
    {
        var (backupRoot, _) = CreateSampleBackup();
        File.Delete(Path.Combine(backupRoot, "Backup_Info", "Manifest.json"));
        var reader = CreateReader();

        var result = await reader.ReadAndValidateAsync(backupRoot, verifySha256: true);

        Assert.Equal(BackupValidationStatus.MissingManifestFallback, result.ValidationStatus);
        Assert.Equal(0, result.VerifiedPackagesCount);
        var pkg = Assert.Single(result.Packages);
        Assert.False(pkg.IsVerified);
        Assert.True(pkg.IsValidForRestoration);
        Assert.Equal("iigd_dch.inf", pkg.OriginalInf);
        Assert.Equal(DriverPackageCategory.Display, pkg.Category);
    }

    [Fact]
    public async Task ReadAndValidateAsync_CorruptedManifestJson_HandlesSafelyWithErrorsAndUnverifiedFallback()
    {
        var (backupRoot, _) = CreateSampleBackup();
        File.WriteAllText(Path.Combine(backupRoot, "Backup_Info", "Manifest.json"), "{ invalid-json !!!");
        var reader = CreateReader();

        var result = await reader.ReadAndValidateAsync(backupRoot, verifySha256: true);

        Assert.Equal(BackupValidationStatus.MissingManifestFallback, result.ValidationStatus);
        Assert.NotEmpty(result.Errors);
        Assert.Equal(0, result.VerifiedPackagesCount);
        Assert.Single(result.Packages);
        Assert.False(result.Packages[0].IsVerified);
    }

    [Fact]
    public async Task ReadAndValidateAsync_MissingInfFile_MarksPackageInvalidForRestoration()
    {
        var (backupRoot, packageDir) = CreateSampleBackup();
        File.Delete(Path.Combine(packageDir, "iigd_dch.inf"));
        var reader = CreateReader();

        var result = await reader.ReadAndValidateAsync(backupRoot, verifySha256: true);

        Assert.Equal(BackupValidationStatus.Invalid, result.ValidationStatus);
        var pkg = Assert.Single(result.Packages);
        Assert.False(pkg.IsValidForRestoration);
        Assert.Contains(pkg.ValidationErrors, e => e.Contains("INF", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ReadAndValidateAsync_ParentFolderWithSingleModelSubfolder_ResolvesAutomatically()
    {
        CreateSampleBackup(computerModel: "Latitude_7440");
        var reader = CreateReader();

        var result = await reader.ReadAndValidateAsync(_rootDir, verifySha256: true);

        Assert.Equal(BackupValidationStatus.ValidWithWarnings, result.ValidationStatus);
        Assert.Equal("Latitude_7440", result.ComputerModel);
        Assert.Single(result.Packages);
    }
}
