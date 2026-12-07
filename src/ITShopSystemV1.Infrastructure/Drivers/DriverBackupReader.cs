using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure.Windows;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Reads and validates organized driver backups (Backup_Info/Manifest.json, INF integrity,
/// required files, signatures, and SHA-256 checksums) strictly read-only on the backup source.
/// </summary>
public sealed class DriverBackupReader : IDriverBackupReader
{
    private const int HashBufferSize = 81920;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IInfParser _infParser;
    private readonly IDriverClassifier _classifier;
    private readonly IDriverSignatureInspector _signatureInspector;
    private readonly IPeMetadataReader _peMetadataReader;
    private readonly IAppLogger _logger;

    public DriverBackupReader(
        IInfParser infParser,
        IDriverClassifier classifier,
        IDriverSignatureInspector signatureInspector,
        IPeMetadataReader peMetadataReader,
        IAppLogger logger)
    {
        _infParser = infParser ?? throw new ArgumentNullException(nameof(infParser));
        _classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));
        _signatureInspector = signatureInspector ?? throw new ArgumentNullException(nameof(signatureInspector));
        _peMetadataReader = peMetadataReader ?? throw new ArgumentNullException(nameof(peMetadataReader));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<DriverBackupDiscoveryResult> ReadAndValidateAsync(
        string backupDirectoryPath,
        bool verifySha256 = true,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(
            () => ReadAndValidateInternalAsync(backupDirectoryPath, verifySha256, cancellationToken),
            cancellationToken);
    }

    private async Task<DriverBackupDiscoveryResult> ReadAndValidateInternalAsync(
        string backupDirectoryPath,
        bool verifySha256,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(backupDirectoryPath))
        {
            return InvalidBackup(string.Empty, "Backup directory path cannot be empty.");
        }

        string fullRoot;
        try
        {
            fullRoot = Path.GetFullPath(backupDirectoryPath.Trim());
        }
        catch (Exception ex)
        {
            return InvalidBackup(backupDirectoryPath, $"Invalid backup directory path: {ex.Message}");
        }

        if (!Directory.Exists(fullRoot))
        {
            return InvalidBackup(fullRoot, $"Backup directory does not exist: '{fullRoot}'.");
        }

        var warnings = new List<string>();
        var errors = new List<string>();

        // If the user selected a parent folder containing a single <Computer_Model>\Backup_Info\Manifest.json, resolve cleanly.
        var manifestPath = Path.Combine(fullRoot, DriverBackupCategoryMapper.BackupInfoFolderName, DriverBackupCategoryMapper.ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            var childManifestRoots = FindChildBackupRoots(fullRoot);
            if (childManifestRoots.Count == 1)
            {
                fullRoot = childManifestRoots[0];
                manifestPath = Path.Combine(fullRoot, DriverBackupCategoryMapper.BackupInfoFolderName, DriverBackupCategoryMapper.ManifestFileName);
                warnings.Add($"Selected parent folder; resolved computer backup folder '{Path.GetFileName(fullRoot)}'.");
            }
            else if (childManifestRoots.Count > 1)
            {
                var names = string.Join(", ", childManifestRoots.Select(Path.GetFileName).Take(5));
                return new DriverBackupDiscoveryResult
                {
                    BackupRootPath = fullRoot,
                    ValidationStatus = BackupValidationStatus.Invalid,
                    ValidationSummary = $"Multiple computer backup folders found ({names}). Select a specific computer model backup folder.",
                    Errors = [$"Multiple computer backup folders found in '{fullRoot}'. Select the specific computer model folder containing Backup_Info\\Manifest.json."]
                };
            }
        }

        if (File.Exists(manifestPath))
        {
            return await ReadFromManifestAsync(fullRoot, manifestPath, verifySha256, warnings, errors, cancellationToken).ConfigureAwait(false);
        }

        // Manifest is missing -> attempt safe unverified fallback discovery.
        warnings.Add("Backup_Info\\Manifest.json was not found. Using safe fallback package discovery (packages are marked unverified).");
        return await DiscoverFallbackPackagesAsync(
            fullRoot,
            manifestPath,
            manifestCorrupted: false,
            warnings,
            errors,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<DriverBackupDiscoveryResult> ReadFromManifestAsync(
        string backupRoot,
        string manifestPath,
        bool verifySha256,
        List<string> warnings,
        List<string> errors,
        CancellationToken cancellationToken)
    {
        DriverBackupManifest? manifest = null;
        try
        {
            await using var stream = new FileStream(
                manifestPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            manifest = await JsonSerializer.DeserializeAsync<DriverBackupManifest>(
                stream,
                SerializerOptions,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning("Failed to parse backup manifest {ManifestPath}: {Message}", manifestPath, ex.Message);
            errors.Add($"Backup_Info\\Manifest.json is corrupted or unreadable: {ex.Message}");
            warnings.Add("Corrupted Manifest.json detected; falling back to disk package inspection. All packages are marked unverified.");
            return await DiscoverFallbackPackagesAsync(
                backupRoot,
                manifestPath,
                manifestCorrupted: true,
                warnings,
                errors,
                cancellationToken).ConfigureAwait(false);
        }

        if (manifest is null || manifest.Packages is null)
        {
            errors.Add("Backup_Info\\Manifest.json is empty or missing its Packages list.");
            warnings.Add("Invalid Manifest.json structure; falling back to disk package inspection. All packages are marked unverified.");
            return await DiscoverFallbackPackagesAsync(
                backupRoot,
                manifestPath,
                manifestCorrupted: true,
                warnings,
                errors,
                cancellationToken).ConfigureAwait(false);
        }

        var validatedPackages = new List<BackupDiscoveryPackage>(manifest.Packages.Count);
        foreach (var entry in manifest.Packages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pkg = await ValidateManifestPackageAsync(backupRoot, entry, verifySha256, cancellationToken).ConfigureAwait(false);
            validatedPackages.Add(pkg);

            foreach (var w in pkg.ValidationWarnings)
            {
                warnings.Add($"{entry.OriginalInf}: {w}");
            }

            foreach (var e in pkg.ValidationErrors)
            {
                errors.Add($"{entry.OriginalInf}: {e}");
            }
        }

        var verifiedCount = validatedPackages.Count(p => p.IsVerified && p.IsValidForRestoration);
        var invalidOrIncompleteCount = validatedPackages.Count(p => !p.IsValidForRestoration || !p.IsVerified);
        var categories = validatedPackages
            .GroupBy(p => string.IsNullOrWhiteSpace(p.CategoryFolder) ? DriverBackupCategoryMapper.GetFolderName(p.Category) : p.CategoryFolder, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CategoryExtractionSummary
            {
                Category = g.First().Category,
                CategoryFolder = g.Key,
                PackageCount = g.Count()
            })
            .ToArray();

        var validationStatus = validatedPackages.Count == 0
            ? BackupValidationStatus.Invalid
            : (invalidOrIncompleteCount > 0 || warnings.Count > 0
                ? BackupValidationStatus.ValidWithWarnings
                : BackupValidationStatus.Valid);

        var summary = validatedPackages.Count == 0
            ? "Backup manifest contains no driver packages."
            : $"Validated {validatedPackages.Count} package(s) across {categories.Length} categories ({verifiedCount} verified, {invalidOrIncompleteCount} incomplete/unverified).";

        return new DriverBackupDiscoveryResult
        {
            BackupRootPath = backupRoot,
            ManifestPath = manifestPath,
            HasManifest = true,
            ManifestCorrupted = false,
            UsedFallbackDiscovery = false,
            ValidationStatus = validationStatus,
            ValidationSummary = summary,
            ComputerModel = string.IsNullOrWhiteSpace(manifest.ComputerModel) ? Path.GetFileName(backupRoot) : manifest.ComputerModel,
            GeneratedUtc = manifest.GeneratedUtc,
            SourceWindowsPath = manifest.SourceWindowsPath,
            IsOnlineSource = manifest.IsOnlineSource,
            UniquePackagesCount = validatedPackages.Count,
            AssociatedDevicesCount = validatedPackages.Sum(p => Math.Max(1, p.AssociatedDeviceDescriptions.Count)),
            CategoriesCount = categories.Length,
            VerifiedPackagesCount = verifiedCount,
            IncompleteOrFailedPackagesCount = invalidOrIncompleteCount,
            Categories = categories,
            Packages = validatedPackages,
            Warnings = warnings,
            Errors = errors
        };
    }

    private async Task<BackupDiscoveryPackage> ValidateManifestPackageAsync(
        string backupRoot,
        DriverBackupManifestPackage entry,
        bool verifySha256,
        CancellationToken cancellationToken)
    {
        var pkgWarnings = new List<string>();
        var pkgErrors = new List<string>();

        var category = ParseCategory(entry.Category);
        var categoryFolder = !string.IsNullOrWhiteSpace(entry.CategoryFolder)
            ? entry.CategoryFolder
            : DriverBackupCategoryMapper.GetFolderName(category);

        var packageDir = !string.IsNullOrWhiteSpace(entry.PackageDirectory)
            ? Path.GetFullPath(Path.Combine(backupRoot, entry.PackageDirectory))
            : string.Empty;

        var dirExists = !string.IsNullOrWhiteSpace(packageDir) &&
                        IsInsideDirectory(packageDir, backupRoot) &&
                        Directory.Exists(packageDir);

        if (!dirExists)
        {
            pkgErrors.Add($"Package folder does not exist: '{entry.PackageDirectory}'.");
        }

        var includedFiles = dirExists
            ? Directory.EnumerateFiles(packageDir, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(packageDir, f))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : Array.Empty<string>();

        long totalSizeBytes = 0;
        if (dirExists)
        {
            foreach (var rel in includedFiles)
            {
                totalSizeBytes += new FileInfo(Path.Combine(packageDir, rel)).Length;
            }
        }

        var infPath = ResolvePackageInfPath(packageDir, entry.OriginalInf, dirExists);
        ParsedInfMetadata? parsedInf = null;
        if (string.IsNullOrWhiteSpace(infPath) || !File.Exists(infPath))
        {
            pkgErrors.Add($"Required INF file '{entry.OriginalInf}' is missing from package directory.");
        }
        else
        {
            parsedInf = _infParser.Parse(infPath, cancellationToken);
            if (!parsedInf.ParsedSuccessfully)
            {
                pkgErrors.Add($"INF file '{Path.GetFileName(infPath)}' could not be parsed: {parsedInf.ErrorMessage}");
            }
        }

        // Check expected catalog & INF-referenced files
        if (dirExists && parsedInf is not null && parsedInf.ParsedSuccessfully)
        {
            if (!string.IsNullOrWhiteSpace(parsedInf.CatalogFile))
            {
                var catName = Path.GetFileName(parsedInf.CatalogFile);
                var hasCat = includedFiles.Any(f => string.Equals(Path.GetFileName(f), catName, StringComparison.OrdinalIgnoreCase));
                if (!hasCat)
                {
                    pkgErrors.Add($"Expected catalog file '{catName}' referenced by INF is missing.");
                }
            }

            if (entry.Verification.VerifiedCatPresent &&
                !includedFiles.Any(f => f.EndsWith(".cat", StringComparison.OrdinalIgnoreCase)))
            {
                pkgErrors.Add("Catalog (.cat) file recorded in manifest is missing on disk.");
            }
        }

        // Verify SHA-256 hashes from Manifest.json
        var sha256Verified = false;
        if (dirExists)
        {
            if (entry.FileHashes is null || entry.FileHashes.Count == 0)
            {
                pkgWarnings.Add("Manifest contains no SHA-256 file hashes for this package.");
            }
            else if (verifySha256)
            {
                var allHashesOk = true;
                foreach (var hashInfo in entry.FileHashes)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var filePath = Path.GetFullPath(Path.Combine(packageDir, hashInfo.RelativePath));
                    if (!IsInsideDirectory(filePath, packageDir) || !File.Exists(filePath))
                    {
                        pkgErrors.Add($"Manifest file missing from disk: '{hashInfo.RelativePath}'.");
                        allHashesOk = false;
                        continue;
                    }

                    var fileInfo = new FileInfo(filePath);
                    if (fileInfo.Length != hashInfo.SizeBytes)
                    {
                        pkgErrors.Add($"Size mismatch for '{hashInfo.RelativePath}': expected {hashInfo.SizeBytes} bytes, found {fileInfo.Length} bytes.");
                        allHashesOk = false;
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(hashInfo.Sha256))
                    {
                        pkgWarnings.Add($"Missing SHA-256 digest for '{hashInfo.RelativePath}'.");
                        allHashesOk = false;
                        continue;
                    }

                    var actualHex = await ComputeSha256HexAsync(filePath, cancellationToken).ConfigureAwait(false);
                    if (!string.Equals(actualHex, hashInfo.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        pkgErrors.Add($"SHA-256 checksum mismatch for '{hashInfo.RelativePath}'.");
                        allHashesOk = false;
                    }
                }

                sha256Verified = allHashesOk;
            }
            else
            {
                // Still confirm every file listed in FileHashes exists
                foreach (var hashInfo in entry.FileHashes)
                {
                    var filePath = Path.GetFullPath(Path.Combine(packageDir, hashInfo.RelativePath));
                    if (!IsInsideDirectory(filePath, packageDir) || !File.Exists(filePath))
                    {
                        pkgErrors.Add($"Manifest file missing from disk: '{hashInfo.RelativePath}'.");
                    }
                }
            }
        }

        var manifestSucceeded = string.Equals(entry.Verification.Status, nameof(OperationStatus.Success), StringComparison.OrdinalIgnoreCase);
        if (!manifestSucceeded)
        {
            pkgWarnings.Add($"Manifest recorded verification status '{entry.Verification.Status}' ({entry.Verification.Message}).");
        }

        var hardwareIds = entry.AssociatedHardwareIds.Count > 0
            ? entry.AssociatedHardwareIds
            : (parsedInf?.HardwareIds ?? Array.Empty<string>());

        var deviceDescriptions = entry.AssociatedDeviceDescriptions.Count > 0
            ? entry.AssociatedDeviceDescriptions
            : (parsedInf?.DeviceDescriptions ?? Array.Empty<string>());

        var driverName = deviceDescriptions.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d))
                         ?? (!string.IsNullOrWhiteSpace(parsedInf?.DriverName) ? parsedInf.DriverName : entry.OriginalInf);

        var architecture = dirExists
            ? DetectPackageArchitecture(packageDir, parsedInf, includedFiles)
            : "Unavailable";

        var digitalSignature = dirExists
            ? _signatureInspector.InspectSignature(
                packageDir,
                parsedInf?.CatalogFile ?? string.Empty,
                includedFiles.Select(f => Path.Combine(packageDir, f)).ToArray(),
                isOnlineTarget: false)
            : "Unavailable";

        var isValid = pkgErrors.Count == 0 && dirExists && !string.IsNullOrWhiteSpace(infPath);
        var isVerified = isValid && manifestSucceeded && (!verifySha256 || sha256Verified);

        return new BackupDiscoveryPackage
        {
            PackageId = entry.PackageId,
            PackageDirectory = entry.PackageDirectory,
            FullPackagePath = packageDir,
            InfPath = infPath ?? string.Empty,
            DriverName = driverName,
            OriginalInf = !string.IsNullOrWhiteSpace(entry.OriginalInf) ? entry.OriginalInf : Path.GetFileName(infPath ?? string.Empty),
            PublishedInf = entry.PublishedInf,
            Provider = !string.IsNullOrWhiteSpace(entry.Provider) ? entry.Provider : (parsedInf?.ProviderName ?? string.Empty),
            Version = !string.IsNullOrWhiteSpace(entry.Version) ? entry.Version : (parsedInf?.Version ?? string.Empty),
            DriverClass = !string.IsNullOrWhiteSpace(entry.DriverClass) ? entry.DriverClass : (parsedInf?.DriverClass ?? string.Empty),
            ClassGuid = !string.IsNullOrWhiteSpace(entry.ClassGuid) ? entry.ClassGuid : (parsedInf?.ClassGuid ?? string.Empty),
            Category = category,
            CategoryFolder = categoryFolder,
            Architecture = architecture,
            DigitalSignature = digitalSignature,
            SizeBytes = totalSizeBytes,
            HasManifestRecord = true,
            ManifestVerificationStatus = entry.Verification.Status,
            IsVerified = isVerified,
            Sha256Verified = sha256Verified,
            IsValidForRestoration = isValid,
            AssociatedHardwareIds = hardwareIds,
            AssociatedDeviceDescriptions = deviceDescriptions,
            FileHashes = entry.FileHashes ?? Array.Empty<ExtractedFileHashInfo>(),
            IncludedFiles = includedFiles,
            ValidationWarnings = pkgWarnings,
            ValidationErrors = pkgErrors
        };
    }

    private Task<DriverBackupDiscoveryResult> DiscoverFallbackPackagesAsync(
        string backupRoot,
        string manifestPath,
        bool manifestCorrupted,
        List<string> warnings,
        List<string> errors,
        CancellationToken cancellationToken)
    {
        var packages = new List<BackupDiscoveryPackage>();
        var discoveredFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var infFile in Directory.EnumerateFiles(backupRoot, "*.inf", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var pkgDir = Path.GetDirectoryName(infFile);
                if (string.IsNullOrWhiteSpace(pkgDir) ||
                    string.Equals(Path.GetFileName(pkgDir), DriverBackupCategoryMapper.BackupInfoFolderName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Deduplicate if multiple .inf exist inside the same package folder; pick primary INF deterministically
                if (!discoveredFolders.Add(pkgDir))
                {
                    continue;
                }

                var pkgWarnings = new List<string>
                {
                    manifestCorrupted
                        ? "Discovered via fallback because Manifest.json is corrupted; integrity hashes unavailable."
                        : "Discovered via fallback without Manifest.json; integrity hashes unavailable."
                };
                var pkgErrors = new List<string>();

                var parsedInf = _infParser.Parse(infFile, cancellationToken);
                if (!parsedInf.ParsedSuccessfully)
                {
                    pkgErrors.Add($"INF file '{Path.GetFileName(infFile)}' failed parsing: {parsedInf.ErrorMessage}");
                }

                var includedFiles = Directory.EnumerateFiles(pkgDir, "*", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(pkgDir, f))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                long totalBytes = 0;
                foreach (var rel in includedFiles)
                {
                    totalBytes += new FileInfo(Path.Combine(pkgDir, rel)).Length;
                }

                if (parsedInf.ParsedSuccessfully && !string.IsNullOrWhiteSpace(parsedInf.CatalogFile))
                {
                    var catName = Path.GetFileName(parsedInf.CatalogFile);
                    if (!includedFiles.Any(f => string.Equals(Path.GetFileName(f), catName, StringComparison.OrdinalIgnoreCase)))
                    {
                        pkgErrors.Add($"Referenced catalog file '{catName}' is missing.");
                    }
                }

                var category = _classifier.Classify(
                    parsedInf.DriverClass,
                    parsedInf.ClassGuid,
                    parsedInf.DriverName,
                    parsedInf.ProviderName,
                    parsedInf.HardwareIds);

                var categoryFolder = DriverBackupCategoryMapper.GetFolderName(category);
                var architecture = DetectPackageArchitecture(pkgDir, parsedInf, includedFiles);
                var signature = _signatureInspector.InspectSignature(
                    pkgDir,
                    parsedInf.CatalogFile,
                    includedFiles.Select(f => Path.Combine(pkgDir, f)).ToArray(),
                    isOnlineTarget: false);

                var relPackageDir = Path.GetRelativePath(backupRoot, pkgDir);
                var driverName = parsedInf.DeviceDescriptions.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d))
                                 ?? (!string.IsNullOrWhiteSpace(parsedInf.DriverName) ? parsedInf.DriverName : Path.GetFileName(infFile));

                packages.Add(new BackupDiscoveryPackage
                {
                    PackageId = $"fallback:{relPackageDir.ToLowerInvariant()}",
                    PackageDirectory = relPackageDir,
                    FullPackagePath = pkgDir,
                    InfPath = infFile,
                    DriverName = driverName,
                    OriginalInf = Path.GetFileName(infFile),
                    PublishedInf = string.Empty,
                    Provider = parsedInf.ProviderName,
                    Version = parsedInf.Version,
                    DriverClass = parsedInf.DriverClass,
                    ClassGuid = parsedInf.ClassGuid,
                    Category = category,
                    CategoryFolder = categoryFolder,
                    Architecture = architecture,
                    DigitalSignature = signature,
                    SizeBytes = totalBytes,
                    HasManifestRecord = false,
                    ManifestVerificationStatus = manifestCorrupted ? "Unverified (Corrupt Manifest)" : "Unverified (No Manifest)",
                    IsVerified = false,
                    Sha256Verified = false,
                    IsValidForRestoration = pkgErrors.Count == 0 && parsedInf.ParsedSuccessfully,
                    AssociatedHardwareIds = parsedInf.HardwareIds,
                    AssociatedDeviceDescriptions = parsedInf.DeviceDescriptions,
                    IncludedFiles = includedFiles,
                    ValidationWarnings = pkgWarnings,
                    ValidationErrors = pkgErrors
                });
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            errors.Add($"Fallback package scan failed: {ex.Message}");
        }

        var categories = packages
            .GroupBy(p => p.CategoryFolder, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CategoryExtractionSummary
            {
                Category = g.First().Category,
                CategoryFolder = g.Key,
                PackageCount = g.Count()
            })
            .ToArray();

        var status = packages.Count == 0
            ? BackupValidationStatus.Invalid
            : BackupValidationStatus.MissingManifestFallback;

        var summary = packages.Count == 0
            ? "No valid driver packages were discovered in the selected folder."
            : $"Discovered {packages.Count} unverified package(s) via fallback inspection ({(manifestCorrupted ? "corrupted manifest" : "missing manifest")}).";

        return Task.FromResult(new DriverBackupDiscoveryResult
        {
            BackupRootPath = backupRoot,
            ManifestPath = File.Exists(manifestPath) ? manifestPath : string.Empty,
            HasManifest = File.Exists(manifestPath),
            ManifestCorrupted = manifestCorrupted,
            UsedFallbackDiscovery = true,
            ValidationStatus = status,
            ValidationSummary = summary,
            ComputerModel = Path.GetFileName(backupRoot),
            UniquePackagesCount = packages.Count,
            AssociatedDevicesCount = packages.Sum(p => Math.Max(1, p.AssociatedDeviceDescriptions.Count)),
            CategoriesCount = categories.Length,
            VerifiedPackagesCount = 0,
            IncompleteOrFailedPackagesCount = packages.Count,
            Categories = categories,
            Packages = packages,
            Warnings = warnings,
            Errors = errors
        });
    }

    private string DetectPackageArchitecture(
        string packageDir,
        ParsedInfMetadata? parsedInf,
        IReadOnlyList<string> includedFiles)
    {
        if (parsedInf is not null && parsedInf.SupportedArchitectures.Count > 0)
        {
            if (parsedInf.SupportedArchitectures.Count > 1)
            {
                return string.Join("/", parsedInf.SupportedArchitectures);
            }

            return parsedInf.SupportedArchitectures[0];
        }

        // Check PE binaries (.sys / .dll) inside the package
        foreach (var rel in includedFiles.Where(f =>
                     f.EndsWith(".sys", StringComparison.OrdinalIgnoreCase) ||
                     f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
        {
            var meta = _peMetadataReader.ReadMetadata(Path.Combine(packageDir, rel));
            if (!string.IsNullOrWhiteSpace(meta.Architecture) &&
                !string.Equals(meta.Architecture, "Unavailable", StringComparison.OrdinalIgnoreCase))
            {
                return meta.Architecture;
            }
        }

        if (parsedInf is not null && !string.IsNullOrWhiteSpace(parsedInf.ArchitectureHint))
        {
            return parsedInf.ArchitectureHint;
        }

        var folderName = Path.GetFileName(packageDir);
        if (folderName.Contains("_amd64_", StringComparison.OrdinalIgnoreCase))
        {
            return "x64";
        }
        if (folderName.Contains("_arm64_", StringComparison.OrdinalIgnoreCase))
        {
            return "ARM64";
        }
        if (folderName.Contains("_x86_", StringComparison.OrdinalIgnoreCase))
        {
            return "x86";
        }

        return "Unavailable";
    }

    private static string? ResolvePackageInfPath(string packageDir, string originalInf, bool dirExists)
    {
        if (!dirExists)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(originalInf))
        {
            var exact = Path.Combine(packageDir, Path.GetFileName(originalInf));
            if (File.Exists(exact))
            {
                return exact;
            }
        }

        return Directory.EnumerateFiles(packageDir, "*.inf", SearchOption.TopDirectoryOnly).FirstOrDefault();
    }

    private static List<string> FindChildBackupRoots(string root)
    {
        var results = new List<string>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var candidateManifest = Path.Combine(dir, DriverBackupCategoryMapper.BackupInfoFolderName, DriverBackupCategoryMapper.ManifestFileName);
                if (File.Exists(candidateManifest))
                {
                    results.Add(dir);
                }
            }
        }
        catch
        {
            // Ignore unreadable folders.
        }

        return results;
    }

    private static DriverPackageCategory ParseCategory(string raw)
    {
        if (!string.IsNullOrWhiteSpace(raw) && Enum.TryParse<DriverPackageCategory>(raw, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return DriverPackageCategory.Other;
    }

    private static bool IsInsideDirectory(string candidatePath, string rootDirectory)
    {
        var fullCandidate = Path.GetFullPath(candidatePath).TrimEnd('\\', '/');
        var fullRoot = Path.GetFullPath(rootDirectory).TrimEnd('\\', '/');
        return fullCandidate.Equals(fullRoot, StringComparison.OrdinalIgnoreCase) ||
               fullCandidate.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> ComputeSha256HexAsync(string filePath, CancellationToken cancellationToken)
    {
        using var sha256 = SHA256.Create();
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            HashBufferSize,
            useAsync: true);

        var hash = await sha256.ComputeHashAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    private static DriverBackupDiscoveryResult InvalidBackup(string path, string error) => new()
    {
        BackupRootPath = path,
        ValidationStatus = BackupValidationStatus.Invalid,
        ValidationSummary = error,
        Errors = [error]
    };
}
