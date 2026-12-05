using System.Diagnostics;
using System.IO;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Read-only-source driver extraction engine organizing unique verified packages under
/// &lt;Destination&gt;\&lt;Computer_Model&gt;\&lt;NN - Category&gt;\&lt;Package_Folder&gt;\ with Backup_Info\Manifest.json.
/// </summary>
public sealed class DriverExtractionService : IDriverExtractionService
{
    private const int CopyBufferSize = 81920;
    private const string TempPartSuffix = ".itshop_part";

    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private readonly IOnlinePackageResolver _onlinePackageResolver;
    private readonly IPackageIntegrityVerifier _packageVerifier;
    private readonly IDiskSpaceProvider _diskSpaceProvider;
    private readonly IMachineModelResolver _machineModelResolver;
    private readonly IBackupManifestWriter _manifestWriter;
    private readonly IAppLogger _logger;

    public DriverExtractionService(
        IOnlinePackageResolver onlinePackageResolver,
        IPackageIntegrityVerifier packageVerifier,
        IDiskSpaceProvider diskSpaceProvider,
        IMachineModelResolver machineModelResolver,
        IBackupManifestWriter manifestWriter,
        IAppLogger logger)
    {
        _onlinePackageResolver = onlinePackageResolver ?? throw new ArgumentNullException(nameof(onlinePackageResolver));
        _packageVerifier = packageVerifier ?? throw new ArgumentNullException(nameof(packageVerifier));
        _diskSpaceProvider = diskSpaceProvider ?? throw new ArgumentNullException(nameof(diskSpaceProvider));
        _machineModelResolver = machineModelResolver ?? throw new ArgumentNullException(nameof(machineModelResolver));
        _manifestWriter = manifestWriter ?? throw new ArgumentNullException(nameof(manifestWriter));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<string> DetectExistingConflicts(DriverExtractionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.DestinationRoot) || request.TargetWindows is null)
        {
            return Array.Empty<string>();
        }

        string fullDestRoot;
        try
        {
            fullDestRoot = Path.GetFullPath(request.DestinationRoot.Trim());
        }
        catch
        {
            return Array.Empty<string>();
        }

        var selectedPackages = SelectTargetPackages(request);
        var (uniquePackages, _) = DeduplicatePackages(selectedPackages);
        var computerModel = _machineModelResolver.ResolveComputerModelFolderName(
            request.TargetWindows,
            request.ComputerModelOverride);
        var backupRoot = request.PreservePackageStructure
            ? Path.Combine(fullDestRoot, computerModel)
            : fullDestRoot;

        var planned = PlanDestinations(uniquePackages, backupRoot, request.PreservePackageStructure);

        var conflicts = new List<string>();
        foreach (var item in planned)
        {
            if (DirectoryHasExistingContent(item.DestinationDirectory))
            {
                conflicts.Add(item.DestinationDirectory);
            }
        }

        return conflicts;
    }

    public async Task<DriverExtractionResult> ExtractDriversAsync(
        DriverExtractionRequest request,
        IProgress<DriverExtractionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var stopwatch = Stopwatch.StartNew();

        var warnings = new List<string>();
        var errors = new List<string>();

        // 1. Validate source Windows target
        var windowsDir = request.TargetWindows?.SystemInfo.WindowsDirectory ?? string.Empty;
        if (request.TargetWindows is null ||
            !request.TargetWindows.IsUsable ||
            string.IsNullOrWhiteSpace(windowsDir) ||
            !Directory.Exists(windowsDir))
        {
            const string invalidTargetMsg = "Target Windows installation is invalid or inaccessible.";
            return new DriverExtractionResult
            {
                Status = OperationStatus.Failed,
                IsOnlineTarget = request.TargetWindows?.IsCurrentWindows ?? false,
                DestinationRoot = request.DestinationRoot ?? string.Empty,
                Elapsed = stopwatch.Elapsed,
                SummaryMessage = invalidTargetMsg,
                Errors = [invalidTargetMsg]
            };
        }

        var isOnlineTarget = request.TargetWindows.IsCurrentWindows;

        // 2. Validate destination path & ensure it never writes inside the source Windows installation
        if (string.IsNullOrWhiteSpace(request.DestinationRoot))
        {
            const string emptyDestMsg = "Destination folder path cannot be empty.";
            return new DriverExtractionResult
            {
                Status = OperationStatus.Failed,
                IsOnlineTarget = isOnlineTarget,
                DestinationRoot = string.Empty,
                Elapsed = stopwatch.Elapsed,
                SummaryMessage = emptyDestMsg,
                Errors = [emptyDestMsg]
            };
        }

        string fullDestRoot;
        string fullSourceWinDir;
        try
        {
            fullDestRoot = Path.GetFullPath(request.DestinationRoot.Trim());
            fullSourceWinDir = Path.GetFullPath(windowsDir.TrimEnd('\\', '/'));
        }
        catch (Exception ex)
        {
            var invalidPathMsg = $"Invalid destination path '{request.DestinationRoot}': {ex.Message}";
            return new DriverExtractionResult
            {
                Status = OperationStatus.Failed,
                IsOnlineTarget = isOnlineTarget,
                DestinationRoot = request.DestinationRoot,
                Elapsed = stopwatch.Elapsed,
                SummaryMessage = invalidPathMsg,
                Errors = [invalidPathMsg]
            };
        }

        if (IsSameOrSubdirectory(fullDestRoot, fullSourceWinDir))
        {
            var sourceWriteMsg = $"Destination '{fullDestRoot}' cannot be inside the source Windows directory '{fullSourceWinDir}'.";
            return new DriverExtractionResult
            {
                Status = OperationStatus.Failed,
                IsOnlineTarget = isOnlineTarget,
                DestinationRoot = fullDestRoot,
                Elapsed = stopwatch.Elapsed,
                SummaryMessage = sourceWriteMsg,
                Errors = [sourceWriteMsg]
            };
        }

        // 3. Select packages according to mode (All / Selected / ByCategory) and deduplicate at package level
        var targetPackages = SelectTargetPackages(request);
        if (targetPackages.Count == 0)
        {
            stopwatch.Stop();
            const string noPkgMsg = "No driver packages matched the requested extraction criteria.";
            return new DriverExtractionResult
            {
                Status = OperationStatus.Skipped,
                IsOnlineTarget = isOnlineTarget,
                DestinationRoot = fullDestRoot,
                Elapsed = stopwatch.Elapsed,
                SummaryMessage = noPkgMsg,
                Warnings = [noPkgMsg]
            };
        }

        var (uniquePackages, duplicatePackagesAvoided) = DeduplicatePackages(targetPackages);
        var computerModel = _machineModelResolver.ResolveComputerModelFolderName(
            request.TargetWindows,
            request.ComputerModelOverride);
        var backupRoot = request.PreservePackageStructure
            ? Path.Combine(fullDestRoot, computerModel)
            : fullDestRoot;

        // 4. Pre-flight disk space check before creating folders or copying files
        var estimatedRequiredBytes = uniquePackages.Sum(p => Math.Max(0L, p.Package.SizeBytes));
        if (_diskSpaceProvider.TryGetAvailableFreeSpace(fullDestRoot, out var availableBytes) &&
            estimatedRequiredBytes > 0 &&
            availableBytes < estimatedRequiredBytes)
        {
            var spaceMsg =
                $"Insufficient destination disk space: required approximately {FormatBytes(estimatedRequiredBytes)}, available {FormatBytes(availableBytes)}.";
            _logger.Warning(spaceMsg);
            return new DriverExtractionResult
            {
                Status = OperationStatus.Failed,
                IsOnlineTarget = isOnlineTarget,
                DestinationRoot = fullDestRoot,
                ComputerModelName = computerModel,
                BackupRootPath = backupRoot,
                TotalRequested = targetPackages.Count,
                UniquePackagesCount = uniquePackages.Count,
                DuplicatePackagesAvoided = duplicatePackagesAvoided,
                FailedCount = uniquePackages.Count,
                Elapsed = stopwatch.Elapsed,
                SummaryMessage = spaceMsg,
                Errors = [spaceMsg]
            };
        }

        // 5. Ensure backup root folder exists
        try
        {
            Directory.CreateDirectory(backupRoot);
        }
        catch (Exception ex)
        {
            var createRootMsg = $"Unable to create destination folder '{backupRoot}': {ex.Message}";
            _logger.Error(ex, "Failed creating backup root {BackupRoot}.", backupRoot);
            return new DriverExtractionResult
            {
                Status = OperationStatus.Failed,
                IsOnlineTarget = isOnlineTarget,
                DestinationRoot = fullDestRoot,
                ComputerModelName = computerModel,
                BackupRootPath = backupRoot,
                TotalRequested = targetPackages.Count,
                UniquePackagesCount = uniquePackages.Count,
                DuplicatePackagesAvoided = duplicatePackagesAvoided,
                FailedCount = uniquePackages.Count,
                Elapsed = stopwatch.Elapsed,
                SummaryMessage = createRootMsg,
                Errors = [createRootMsg]
            };
        }

        // 6. Plan deterministic, collision-free category destination directories
        var plannedPackages = PlanDestinations(uniquePackages, backupRoot, request.PreservePackageStructure);

        var results = new List<DriverPackageExtractionResult>(plannedPackages.Count);
        var succeededCount = 0;
        var verifiedCount = 0;
        var incompleteCount = 0;
        var failedCount = 0;
        var skippedCount = 0;
        long totalBytesCopied = 0;
        var wasCancelled = false;

        _logger.Information(
            "Starting organized driver extraction ({Mode}, {TargetMode}, Model={ComputerModel}): {UniqueCount} unique package(s) ({Deduped} duplicates avoided) -> {BackupRoot}",
            request.Mode,
            isOnlineTarget ? "Online" : "Offline",
            computerModel,
            plannedPackages.Count,
            duplicatePackagesAvoided,
            backupRoot);

        try
        {
            for (var i = 0; i < plannedPackages.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var plan = plannedPackages[i];
                var pkg = plan.Entry.Package;

                progress?.Report(new DriverExtractionProgress
                {
                    Percentage = (double)i / plannedPackages.Count * 100.0,
                    CurrentPackageName = pkg.DriverName,
                    ProcessedCount = i,
                    TotalCount = plannedPackages.Count,
                    SucceededCount = succeededCount,
                    FailedCount = failedCount,
                    SkippedCount = skippedCount,
                    Message = $"Extracting {pkg.DriverName} [{plan.CategoryFolder}] ({i + 1}/{plannedPackages.Count})..."
                });

                var pkgResult = await ExtractSinglePackageAsync(
                    plan,
                    fullSourceWinDir,
                    isOnlineTarget,
                    request.VerifyExtractedFiles,
                    request.ExistingBehavior,
                    cancellationToken).ConfigureAwait(false);

                results.Add(pkgResult);

                switch (pkgResult.Status)
                {
                    case OperationStatus.Success:
                        succeededCount++;
                        verifiedCount++;
                        totalBytesCopied += pkgResult.BytesCopied;
                        break;
                    case OperationStatus.VerificationFailed:
                        incompleteCount++;
                        failedCount++;
                        errors.Add($"{pkg.DriverName} ({pkg.InfName}): {pkgResult.Message}");
                        break;
                    case OperationStatus.Skipped:
                        skippedCount++;
                        warnings.Add($"{pkg.InfName}: {pkgResult.Message}");
                        break;
                    default:
                        failedCount++;
                        errors.Add($"{pkg.DriverName} ({pkg.InfName}): {pkgResult.Message}");
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
            _logger.Information("Driver extraction cancelled after {Processed}/{Total} package(s).", results.Count, plannedPackages.Count);
        }

        // 7. Compute category breakdown & write Backup_Info/Manifest.json for extracted/recorded packages
        var categoryBreakdown = results
            .Where(r => r.Status == OperationStatus.Success)
            .GroupBy(r => r.CategoryFolder, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CategoryExtractionSummary
            {
                Category = g.First().Category,
                CategoryFolder = g.Key,
                PackageCount = g.Count()
            })
            .ToArray();

        var associatedDevicesCount = results
            .Where(r => r.Status == OperationStatus.Success)
            .Sum(r => Math.Max(1, r.AssociatedDeviceDescriptions.Count));

        var manifestPath = string.Empty;
        if (results.Any(r => r.Status == OperationStatus.Success))
        {
            try
            {
                var manifest = BuildManifest(
                    computerModel,
                    fullSourceWinDir,
                    isOnlineTarget,
                    backupRoot,
                    duplicatePackagesAvoided,
                    categoryBreakdown,
                    results);

                manifestPath = await _manifestWriter.WriteManifestAsync(
                    backupRoot,
                    manifest,
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                var manifestErr = $"Failed writing Backup_Info/Manifest.json: {ex.Message}";
                _logger.Warning(manifestErr);
                warnings.Add(manifestErr);
            }
        }

        stopwatch.Stop();

        var overallStatus = DetermineOverallStatus(
            wasCancelled,
            plannedPackages.Count,
            succeededCount,
            failedCount,
            skippedCount);

        var summaryMessage = wasCancelled
            ? $"Extraction cancelled. Verified: {verifiedCount}, Failed: {failedCount}, Skipped: {skippedCount}."
            : $"Extraction complete: {verifiedCount} verified across {categoryBreakdown.Length} categories, {incompleteCount} incomplete, {failedCount - incompleteCount} failed, {skippedCount} skipped ({FormatBytes(totalBytesCopied)}).";

        progress?.Report(new DriverExtractionProgress
        {
            Percentage = wasCancelled ? (double)results.Count / plannedPackages.Count * 100.0 : 100.0,
            CurrentPackageName = string.Empty,
            ProcessedCount = results.Count,
            TotalCount = plannedPackages.Count,
            SucceededCount = succeededCount,
            FailedCount = failedCount,
            SkippedCount = skippedCount,
            Message = summaryMessage
        });

        _logger.Information(
            "Driver extraction finished ({Status}): Unique={Unique}, Deduped={Deduped}, Verified={Verified}, Incomplete={Incomplete}, Failed={Failed}, Skipped={Skipped}, Categories={Categories}, Elapsed={Elapsed}",
            overallStatus,
            plannedPackages.Count,
            duplicatePackagesAvoided,
            verifiedCount,
            incompleteCount,
            failedCount,
            skippedCount,
            categoryBreakdown.Length,
            stopwatch.Elapsed);

        return new DriverExtractionResult
        {
            Status = overallStatus,
            IsOnlineTarget = isOnlineTarget,
            DestinationRoot = fullDestRoot,
            ComputerModelName = computerModel,
            BackupRootPath = backupRoot,
            ManifestPath = manifestPath,
            TotalRequested = targetPackages.Count,
            UniquePackagesCount = plannedPackages.Count,
            DuplicatePackagesAvoided = duplicatePackagesAvoided,
            AssociatedDevicesCount = associatedDevicesCount,
            SucceededCount = succeededCount,
            VerifiedCount = verifiedCount,
            IncompleteCount = incompleteCount,
            FailedCount = failedCount,
            SkippedCount = skippedCount,
            CategoryCount = categoryBreakdown.Length,
            TotalBytesCopied = totalBytesCopied,
            Elapsed = stopwatch.Elapsed,
            WasCancelled = wasCancelled,
            SummaryMessage = summaryMessage,
            CategoryBreakdown = categoryBreakdown,
            PackageResults = results,
            Warnings = warnings,
            Errors = errors
        };
    }

    private async Task<DriverPackageExtractionResult> ExtractSinglePackageAsync(
        PlannedPackageDestination plan,
        string sourceWindowsDirectory,
        bool isOnlineTarget,
        bool verifyExtractedFiles,
        ExistingDestinationBehavior existingBehavior,
        CancellationToken cancellationToken)
    {
        var pkg = plan.Entry.Package;
        var destinationDirectory = plan.DestinationDirectory;
        var normalizedCategory = DriverBackupCategoryMapper.NormalizeBackupCategory(pkg.Category);

        if (pkg.Status == DriverPackageStatus.FailedAnalysis)
        {
            return BuildResult(
                plan,
                normalizedCategory,
                pkg.PackageLocation,
                OperationStatus.Skipped,
                message: string.IsNullOrWhiteSpace(pkg.StatusReason)
                    ? "Skipped package that failed analysis during scan."
                    : $"Skipped: {pkg.StatusReason}");
        }

        if (DirectoryHasExistingContent(destinationDirectory))
        {
            if (existingBehavior == ExistingDestinationBehavior.SkipExisting)
            {
                return BuildResult(
                    plan,
                    normalizedCategory,
                    pkg.PackageLocation,
                    OperationStatus.Skipped,
                    message: "Destination already exists; skipped.");
            }

            if (existingBehavior == ExistingDestinationBehavior.FailIfExists)
            {
                return BuildResult(
                    plan,
                    normalizedCategory,
                    pkg.PackageLocation,
                    OperationStatus.Failed,
                    message: "Destination already exists and overwrite was not confirmed.");
            }
        }

        if (!TryResolvePackageSourceFiles(
                pkg,
                sourceWindowsDirectory,
                isOnlineTarget,
                out var resolvedSourceRoot,
                out var sourceFiles,
                out var resolveError))
        {
            return BuildResult(
                plan,
                normalizedCategory,
                pkg.PackageLocation,
                OperationStatus.Failed,
                message: resolveError);
        }

        var expectCatalog = !string.IsNullOrWhiteSpace(pkg.CatalogFile) ||
                            sourceFiles.Any(f => f.RelativeDestPath.EndsWith(".cat", StringComparison.OrdinalIgnoreCase));

        if (expectCatalog && !sourceFiles.Any(f => f.RelativeDestPath.EndsWith(".cat", StringComparison.OrdinalIgnoreCase)))
        {
            return BuildResult(
                plan,
                normalizedCategory,
                resolvedSourceRoot,
                OperationStatus.VerificationFailed,
                message: $"Incomplete source package: declared catalog '{pkg.CatalogFile}' is missing.");
        }

        var exactPackageBytes = sourceFiles.Sum(f => f.Length);
        if (_diskSpaceProvider.TryGetAvailableFreeSpace(destinationDirectory, out var freeBytes) &&
            freeBytes < exactPackageBytes)
        {
            return BuildResult(
                plan,
                normalizedCategory,
                resolvedSourceRoot,
                OperationStatus.Failed,
                message: $"Insufficient disk space for package ({FormatBytes(exactPackageBytes)} required, {FormatBytes(freeBytes)} available).");
        }

        var createdNewPackageDir = !Directory.Exists(destinationDirectory);
        var expectations = new List<ExtractedFileExpectation>(sourceFiles.Count);
        var tempFilesCreated = new List<string>();
        long bytesCopied = 0;

        try
        {
            Directory.CreateDirectory(destinationDirectory);

            foreach (var srcFile in sourceFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var destFilePath = Path.Combine(destinationDirectory, srcFile.RelativeDestPath);
                var destSubDir = Path.GetDirectoryName(destFilePath);
                if (!string.IsNullOrWhiteSpace(destSubDir))
                {
                    Directory.CreateDirectory(destSubDir);
                }

                var tempPath = destFilePath + TempPartSuffix;
                tempFilesCreated.Add(tempPath);

                await CopyFileReadOnlySourceAsync(srcFile.FullSourcePath, tempPath, cancellationToken).ConfigureAwait(false);

                if (File.Exists(destFilePath))
                {
                    var attrs = File.GetAttributes(destFilePath);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(destFilePath, attrs & ~FileAttributes.ReadOnly);
                    }
                }

                File.Move(tempPath, destFilePath, overwrite: true);
                tempFilesCreated.Remove(tempPath);

                bytesCopied += srcFile.Length;
                expectations.Add(new ExtractedFileExpectation(
                    srcFile.FullSourcePath,
                    destFilePath,
                    srcFile.RelativeDestPath,
                    srcFile.Length));
            }

            var verification = await _packageVerifier.VerifyAsync(
                expectations,
                expectCatalog,
                verifyExtractedFiles,
                cancellationToken).ConfigureAwait(false);

            if (!verification.IsValid)
            {
                CleanupIncompletePackage(destinationDirectory, createdNewPackageDir, tempFilesCreated);
                return BuildResult(
                    plan,
                    normalizedCategory,
                    resolvedSourceRoot,
                    OperationStatus.VerificationFailed,
                    filesCopied: expectations.Count,
                    bytesCopied: bytesCopied,
                    verifiedInf: verification.VerifiedInfPresent,
                    verifiedCat: verification.VerifiedCatPresent,
                    verifiedSysCount: verification.VerifiedSysCount,
                    sha256Verified: verification.Sha256Verified,
                    fileHashes: verification.FileHashes,
                    message: verification.FailureReason);
            }

            return BuildResult(
                plan,
                normalizedCategory,
                resolvedSourceRoot,
                OperationStatus.Success,
                filesCopied: expectations.Count,
                bytesCopied: bytesCopied,
                verifiedInf: verification.VerifiedInfPresent,
                verifiedCat: verification.VerifiedCatPresent,
                verifiedSysCount: verification.VerifiedSysCount,
                sha256Verified: verification.Sha256Verified,
                fileHashes: verification.FileHashes,
                message: verifyExtractedFiles
                    ? $"Extracted and verified {expectations.Count} file(s) (SHA-256)."
                    : $"Extracted and verified {expectations.Count} file(s) (Size & Manifest).");
        }
        catch (OperationCanceledException)
        {
            CleanupIncompletePackage(destinationDirectory, createdNewPackageDir, tempFilesCreated);
            throw;
        }
        catch (Exception ex)
        {
            CleanupIncompletePackage(destinationDirectory, createdNewPackageDir, tempFilesCreated);
            _logger.Warning("Failed extracting package {InfName} from {Source}: {Message}", pkg.InfName, resolvedSourceRoot, ex.Message);

            return BuildResult(
                plan,
                normalizedCategory,
                resolvedSourceRoot,
                OperationStatus.Failed,
                message: ex.Message);
        }
    }

    private static DriverPackageExtractionResult BuildResult(
        PlannedPackageDestination plan,
        DriverPackageCategory normalizedCategory,
        string sourcePath,
        OperationStatus status,
        int filesCopied = 0,
        long bytesCopied = 0,
        bool verifiedInf = false,
        bool verifiedCat = false,
        int verifiedSysCount = 0,
        bool sha256Verified = false,
        IReadOnlyList<ExtractedFileHashInfo>? fileHashes = null,
        string message = "")
    {
        var pkg = plan.Entry.Package;
        return new DriverPackageExtractionResult
        {
            PackageId = pkg.Id,
            DriverName = pkg.DriverName,
            InfName = pkg.InfName,
            OriginalInfName = pkg.OriginalInfName,
            PublishedInfName = pkg.PublishedInfName,
            ProviderName = pkg.ProviderName,
            Version = pkg.Version,
            DriverClass = pkg.DriverClass,
            ClassGuid = pkg.ClassGuid,
            Category = normalizedCategory,
            CategoryFolder = plan.CategoryFolder,
            PackageSource = pkg.PackageSource,
            SourcePath = sourcePath,
            DestinationPath = plan.DestinationDirectory,
            Status = status,
            FilesCopied = filesCopied,
            BytesCopied = bytesCopied,
            VerifiedInfPresent = verifiedInf,
            VerifiedCatPresent = verifiedCat,
            VerifiedSysCount = verifiedSysCount,
            Sha256Verified = sha256Verified,
            AssociatedHardwareIds = plan.Entry.MergedHardwareIds,
            AssociatedDeviceDescriptions = plan.Entry.MergedDeviceDescriptions,
            FileHashes = fileHashes ?? Array.Empty<ExtractedFileHashInfo>(),
            Message = message
        };
    }

    private static DriverBackupManifest BuildManifest(
        string computerModel,
        string sourceWindowsPath,
        bool isOnlineSource,
        string backupRoot,
        int duplicatePackagesAvoided,
        IReadOnlyList<CategoryExtractionSummary> categoryBreakdown,
        IReadOnlyList<DriverPackageExtractionResult> results)
    {
        var manifestPackages = results
            .Where(r => r.Status is OperationStatus.Success or OperationStatus.VerificationFailed)
            .Select(r => new DriverBackupManifestPackage
            {
                PackageId = r.PackageId,
                PackageDirectory = !string.IsNullOrWhiteSpace(r.DestinationPath)
                    ? Path.GetRelativePath(backupRoot, r.DestinationPath)
                    : string.Empty,
                Category = r.Category.ToString(),
                CategoryFolder = r.CategoryFolder,
                Provider = r.ProviderName,
                OriginalInf = r.OriginalInfName,
                PublishedInf = r.PublishedInfName,
                Version = r.Version,
                DriverClass = r.DriverClass,
                ClassGuid = r.ClassGuid,
                AssociatedHardwareIds = r.AssociatedHardwareIds,
                AssociatedDeviceDescriptions = r.AssociatedDeviceDescriptions,
                Source = new DriverBackupManifestSource
                {
                    PackageSource = r.PackageSource,
                    SourcePath = r.SourcePath,
                    IsOnlineSource = isOnlineSource
                },
                Verification = new DriverBackupManifestVerification
                {
                    Status = r.Status.ToString(),
                    VerifiedInfPresent = r.VerifiedInfPresent,
                    VerifiedCatPresent = r.VerifiedCatPresent,
                    VerifiedSysCount = r.VerifiedSysCount,
                    Sha256Verified = r.Sha256Verified,
                    Message = r.Message
                },
                FileHashes = r.FileHashes
            })
            .ToArray();

        return new DriverBackupManifest
        {
            GeneratedUtc = DateTimeOffset.UtcNow,
            ComputerModel = computerModel,
            SourceWindowsPath = sourceWindowsPath,
            IsOnlineSource = isOnlineSource,
            UniquePackagesCount = manifestPackages.Length,
            AssociatedDevicesCount = manifestPackages.Sum(p => Math.Max(1, p.AssociatedDeviceDescriptions.Count)),
            DuplicatePackagesAvoided = duplicatePackagesAvoided,
            CategoriesCount = categoryBreakdown.Count,
            Categories = categoryBreakdown,
            Packages = manifestPackages
        };
    }

    private static (List<DeduplicatedPackageEntry> UniquePackages, int DuplicatesAvoided) DeduplicatePackages(
        IReadOnlyList<DriverPackageInfo> packages)
    {
        var entriesByKey = new Dictionary<string, DeduplicatedPackageEntry>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<DeduplicatedPackageEntry>(packages.Count);
        var duplicatesAvoided = 0;

        foreach (var pkg in packages)
        {
            var identityKey = ComputeCanonicalPackageIdentity(pkg);
            if (entriesByKey.TryGetValue(identityKey, out var existing))
            {
                existing.MergeAssociations(pkg);
                duplicatesAvoided++;
            }
            else
            {
                var entry = new DeduplicatedPackageEntry(pkg);
                entriesByKey[identityKey] = entry;
                ordered.Add(entry);
            }
        }

        return (ordered, duplicatesAvoided);
    }

    private static string ComputeCanonicalPackageIdentity(DriverPackageInfo pkg)
    {
        if (string.Equals(pkg.PackageSource, "DriverStore", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(pkg.PackageLocation))
        {
            return $"store:{NormalizePathForKey(pkg.PackageLocation)}";
        }

        if (!string.IsNullOrWhiteSpace(pkg.InfPath))
        {
            return $"inf:{NormalizePathForKey(pkg.InfPath)}";
        }

        if (!string.IsNullOrWhiteSpace(pkg.OriginalInfName) || !string.IsNullOrWhiteSpace(pkg.PublishedInfName))
        {
            return $"meta:{pkg.OriginalInfName}|{pkg.PublishedInfName}|{pkg.Version}|{pkg.ClassGuid}|{pkg.CatalogFile}".ToLowerInvariant();
        }

        return $"id:{pkg.Id}".ToLowerInvariant();
    }

    private static string NormalizePathForKey(string path)
    {
        var trimmed = path.Trim().TrimEnd('\\', '/');
        try
        {
            return Path.GetFullPath(trimmed).TrimEnd('\\', '/').ToLowerInvariant();
        }
        catch
        {
            return trimmed.ToLowerInvariant();
        }
    }

    private bool TryResolvePackageSourceFiles(
        DriverPackageInfo pkg,
        string sourceWindowsDirectory,
        bool isOnlineTarget,
        out string resolvedSourceRoot,
        out List<SourcePackageFile> files,
        out string errorMessage)
    {
        files = new List<SourcePackageFile>();
        resolvedSourceRoot = pkg.PackageLocation;
        errorMessage = string.Empty;

        // Online-only enrichment: if a live Windows INF wasn't matched to DriverStore during scan, query SetupAPI now.
        if (isOnlineTarget &&
            !string.Equals(pkg.PackageSource, "DriverStore", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(pkg.InfPath) &&
            _onlinePackageResolver.TryResolveDriverStoreFolder(pkg.InfPath, out var onlineStoreDir))
        {
            resolvedSourceRoot = onlineStoreDir;
        }

        var infFolder = Path.Combine(sourceWindowsDirectory, "INF");
        var isDriverStorePackage = !string.IsNullOrWhiteSpace(resolvedSourceRoot) &&
                                   Directory.Exists(resolvedSourceRoot) &&
                                   !string.Equals(
                                       Path.GetFullPath(resolvedSourceRoot).TrimEnd('\\', '/'),
                                       Path.GetFullPath(infFolder).TrimEnd('\\', '/'),
                                       StringComparison.OrdinalIgnoreCase);

        if (isDriverStorePackage)
        {
            try
            {
                foreach (var fullFile in Directory.EnumerateFiles(resolvedSourceRoot, "*", SearchOption.AllDirectories))
                {
                    var info = new FileInfo(fullFile);
                    var rel = Path.GetRelativePath(resolvedSourceRoot, fullFile);
                    files.Add(new SourcePackageFile(fullFile, rel, info.Length));
                }

                if (files.Count == 0)
                {
                    errorMessage = $"DriverStore package directory '{resolvedSourceRoot}' is empty.";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = $"Unable to access source package directory '{resolvedSourceRoot}': {ex.Message}";
                return false;
            }
        }

        if (string.IsNullOrWhiteSpace(pkg.InfPath) || !File.Exists(pkg.InfPath))
        {
            errorMessage = $"Source package location '{pkg.PackageLocation}' and INF '{pkg.InfPath}' do not exist or are inaccessible.";
            return false;
        }

        try
        {
            resolvedSourceRoot = Path.GetDirectoryName(pkg.InfPath) ?? sourceWindowsDirectory;
            var infFileInfo = new FileInfo(pkg.InfPath);
            files.Add(new SourcePackageFile(pkg.InfPath, Path.GetFileName(pkg.InfPath), infFileInfo.Length));

            var searchDirs = new[]
            {
                resolvedSourceRoot,
                Path.Combine(sourceWindowsDirectory, "System32", "drivers"),
                Path.Combine(sourceWindowsDirectory, "System32"),
                Path.Combine(sourceWindowsDirectory, "SysWOW64")
            };

            if (!string.IsNullOrWhiteSpace(pkg.CatalogFile))
            {
                var catName = Path.GetFileName(pkg.CatalogFile);
                var catPath = FindFileInSearchDirs(catName, searchDirs);
                if (!string.IsNullOrWhiteSpace(catPath))
                {
                    files.Add(new SourcePackageFile(catPath, catName, new FileInfo(catPath).Length));
                }
            }

            foreach (var referenced in pkg.IncludedFiles)
            {
                if (string.IsNullOrWhiteSpace(referenced))
                {
                    continue;
                }

                var refName = Path.GetFileName(referenced);
                if (files.Any(f => string.Equals(f.RelativeDestPath, refName, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var foundPath = FindFileInSearchDirs(refName, searchDirs);
                if (!string.IsNullOrWhiteSpace(foundPath))
                {
                    files.Add(new SourcePackageFile(foundPath, refName, new FileInfo(foundPath).Length));
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Unable to read standalone INF package '{pkg.InfPath}': {ex.Message}";
            return false;
        }
    }

    private static string? FindFileInSearchDirs(string fileName, string[] searchDirs)
    {
        foreach (var dir in searchDirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                continue;
            }

            var candidate = Path.Combine(dir, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static async Task CopyFileReadOnlySourceAsync(
        string sourceFilePath,
        string destinationTempPath,
        CancellationToken cancellationToken)
    {
        await using var sourceStream = new FileStream(
            sourceFilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            CopyBufferSize,
            useAsync: true);

        await using var destStream = new FileStream(
            destinationTempPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            CopyBufferSize,
            useAsync: true);

        await sourceStream.CopyToAsync(destStream, CopyBufferSize, cancellationToken).ConfigureAwait(false);
        await destStream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void CleanupIncompletePackage(
        string destinationDirectory,
        bool createdNewPackageDir,
        List<string> tempFilesCreated)
    {
        foreach (var tempFile in tempFilesCreated)
        {
            try
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }

        if (createdNewPackageDir && Directory.Exists(destinationDirectory))
        {
            try
            {
                Directory.Delete(destinationDirectory, recursive: true);
            }
            catch
            {
                // Best-effort incomplete package folder cleanup.
            }
        }
    }

    private static IReadOnlyList<DriverPackageInfo> SelectTargetPackages(DriverExtractionRequest request)
    {
        if (request.Packages is null || request.Packages.Count == 0)
        {
            return Array.Empty<DriverPackageInfo>();
        }

        if (request.Mode == DriverExtractionMode.ByCategory && request.CategoryFilter.HasValue)
        {
            var targetBucket = DriverBackupCategoryMapper.NormalizeBackupCategory(request.CategoryFilter.Value);
            return request.Packages
                .Where(p => DriverBackupCategoryMapper.NormalizeBackupCategory(p.Category) == targetBucket)
                .ToArray();
        }

        return request.Packages;
    }

    private static List<PlannedPackageDestination> PlanDestinations(
        IReadOnlyList<DeduplicatedPackageEntry> packages,
        string backupRoot,
        bool preservePackageStructure)
    {
        var planned = new List<PlannedPackageDestination>(packages.Count);
        var allocatedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in packages)
        {
            var pkg = entry.Package;
            var baseFolderName = DeterminePackageFolderName(pkg);
            var categoryFolder = DriverBackupCategoryMapper.GetFolderName(pkg.Category);

            var candidateDir = preservePackageStructure
                ? Path.Combine(backupRoot, categoryFolder, baseFolderName)
                : Path.Combine(backupRoot, baseFolderName);

            if (!allocatedPaths.Add(candidateDir))
            {
                var suffixBase = SanitizePathSegment(
                    !string.IsNullOrWhiteSpace(pkg.PublishedInfName)
                        ? Path.GetFileNameWithoutExtension(pkg.PublishedInfName)
                        : Path.GetFileNameWithoutExtension(pkg.InfName),
                    "pkg");

                var counter = 2;
                string uniqueDir;
                do
                {
                    uniqueDir = $"{candidateDir}_{suffixBase}_{counter}";
                    counter++;
                } while (!allocatedPaths.Add(uniqueDir));

                candidateDir = uniqueDir;
            }

            planned.Add(new PlannedPackageDestination(entry, categoryFolder, candidateDir));
        }

        return planned;
    }

    private static string DeterminePackageFolderName(DriverPackageInfo pkg)
    {
        if (!string.IsNullOrWhiteSpace(pkg.PackageLocation))
        {
            var leaf = Path.GetFileName(pkg.PackageLocation.TrimEnd('\\', '/'));
            if (!string.IsNullOrWhiteSpace(leaf) &&
                !string.Equals(leaf, "INF", StringComparison.OrdinalIgnoreCase))
            {
                return SanitizePathSegment(leaf, "DriverPackage");
            }
        }

        var infBase = !string.IsNullOrWhiteSpace(pkg.OriginalInfName)
            ? Path.GetFileNameWithoutExtension(pkg.OriginalInfName)
            : Path.GetFileNameWithoutExtension(pkg.InfName);

        if (!string.IsNullOrWhiteSpace(pkg.PublishedInfName) &&
            !string.Equals(pkg.PublishedInfName, pkg.OriginalInfName, StringComparison.OrdinalIgnoreCase))
        {
            infBase = $"{infBase}_{Path.GetFileNameWithoutExtension(pkg.PublishedInfName)}";
        }

        return SanitizePathSegment(infBase, "DriverPackage");
    }

    private static string SanitizePathSegment(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "Unavailable", StringComparison.OrdinalIgnoreCase))
        {
            return fallback;
        }

        var invalid = Path.GetInvalidFileNameChars();
        var chars = raw.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var cleaned = new string(chars).Trim().TrimEnd('.', ' ');

        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return fallback;
        }

        if (ReservedWindowsNames.Contains(cleaned))
        {
            cleaned = $"_{cleaned}";
        }

        return cleaned.Length > 80 ? cleaned[..80].TrimEnd('.', ' ') : cleaned;
    }

    private static bool DirectoryHasExistingContent(string directoryPath)
    {
        try
        {
            return Directory.Exists(directoryPath) && Directory.EnumerateFileSystemEntries(directoryPath).Any();
        }
        catch
        {
            return false;
        }
    }

    private static bool IsSameOrSubdirectory(string candidatePath, string basePath)
    {
        var normCandidate = Path.GetFullPath(candidatePath).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var normBase = Path.GetFullPath(basePath).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return normCandidate.StartsWith(normBase, StringComparison.OrdinalIgnoreCase);
    }

    private static OperationStatus DetermineOverallStatus(
        bool wasCancelled,
        int totalRequested,
        int succeededCount,
        int failedCount,
        int skippedCount)
    {
        if (wasCancelled)
        {
            return OperationStatus.Cancelled;
        }

        if (totalRequested == 0 || (succeededCount == 0 && failedCount == 0 && skippedCount > 0))
        {
            return OperationStatus.Skipped;
        }

        if (failedCount == 0 && skippedCount == 0 && succeededCount > 0)
        {
            return OperationStatus.Success;
        }

        if (succeededCount > 0)
        {
            return OperationStatus.PartialSuccess;
        }

        return OperationStatus.Failed;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return unit == 0 ? $"{size:0} {units[unit]}" : $"{size:0.##} {units[unit]}";
    }

    private sealed class DeduplicatedPackageEntry
    {
        private readonly List<string> _hardwareIds = [];
        private readonly HashSet<string> _seenHardwareIds = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _deviceDescriptions = [];
        private readonly HashSet<string> _seenDeviceDescriptions = new(StringComparer.OrdinalIgnoreCase);

        public DeduplicatedPackageEntry(DriverPackageInfo primary)
        {
            Package = primary;
            MergeAssociations(primary);
        }

        public DriverPackageInfo Package { get; }
        public IReadOnlyList<string> MergedHardwareIds => _hardwareIds;
        public IReadOnlyList<string> MergedDeviceDescriptions => _deviceDescriptions;

        public void MergeAssociations(DriverPackageInfo pkg)
        {
            foreach (var desc in pkg.DeviceDescriptions)
            {
                if (!string.IsNullOrWhiteSpace(desc) && _seenDeviceDescriptions.Add(desc))
                {
                    _deviceDescriptions.Add(desc);
                }
            }

            if (!string.IsNullOrWhiteSpace(pkg.DriverName) &&
                !string.Equals(pkg.DriverName, "Unavailable", StringComparison.OrdinalIgnoreCase) &&
                _seenDeviceDescriptions.Add(pkg.DriverName))
            {
                _deviceDescriptions.Add(pkg.DriverName);
            }

            foreach (var hwid in pkg.HardwareIds)
            {
                if (!string.IsNullOrWhiteSpace(hwid) && _seenHardwareIds.Add(hwid))
                {
                    _hardwareIds.Add(hwid);
                }
            }
        }
    }

    private sealed record PlannedPackageDestination(
        DeduplicatedPackageEntry Entry,
        string CategoryFolder,
        string DestinationDirectory);

    private sealed record SourcePackageFile(string FullSourcePath, string RelativeDestPath, long Length);
}
