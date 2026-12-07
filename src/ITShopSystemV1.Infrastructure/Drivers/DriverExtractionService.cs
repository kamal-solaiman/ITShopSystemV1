using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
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
    private const int CopyBufferSize = 1024 * 1024;
    private const string StagingSuffix = ".itshop_tmp";
    private const string ReplacedSuffix = ".itshop_old";
    private const string LegacyTempPartSuffix = ".itshop_part";
    private const string SystemCatRootGuid = "{F750E6C3-38EE-11D1-85E5-00C04FC295EE}";
    private const int MaxMissingFilesListed = 10;
    private const int MaxSafePathLength = 259;
    private const double CopyPhaseProgressShare = 0.95; // the rest of the package's progress is the verification step
    private static readonly TimeSpan ByteProgressInterval = TimeSpan.FromMilliseconds(200);
    private const int ManifestCheckpointPackageInterval = 5;
    private static readonly TimeSpan ManifestCheckpointTimeInterval = TimeSpan.FromSeconds(15);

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
        var targetPackages = SelectTargetPackagesCore(request, out var selection);
        if (selection.SkippedInactive > 0)
        {
            _logger.Information("Skipped {Count} package(s) not bound to any installed device (active drivers only).", selection.SkippedInactive);
            warnings.Add($"{selection.SkippedInactive} driver package(s) not bound to any installed device were skipped (active drivers only).");
        }

        if (selection.KeptWithUnknownUsage > 0)
        {
            warnings.Add(
                $"Driver usage could not be determined for {selection.KeptWithUnknownUsage} package(s) " +
                "(offline Windows), so they were kept.");
        }

        if (selection.SkippedOlderVersions > 0)
        {
            _logger.Information("Skipped {Count} older driver version(s) (latest version only).", selection.SkippedOlderVersions);
            warnings.Add($"{selection.SkippedOlderVersions} older driver version(s) were skipped (keeping the latest version of each driver).");
        }

        if (selection.SkippedUnverifiedUsage > 0)
        {
            warnings.Add(
                $"{selection.SkippedUnverifiedUsage} skipped older version(s) could not be checked against installed devices " +
                "(offline Windows), so a version that is actually active may have been left out.");
        }

        if (request.ExcludeInboxPackages)
        {
            var excludedInbox = request.Packages?.Count(p => p.IsInbox) ?? 0;
            if (excludedInbox > 0)
            {
                _logger.Information("Excluded {Count} Microsoft inbox driver package(s) from extraction (third-party drivers only).", excludedInbox);
                warnings.Add($"{excludedInbox} Microsoft inbox package(s) were excluded (third-party drivers only).");
            }
        }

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
        var freeSpaceKnown = _diskSpaceProvider.TryGetAvailableFreeSpace(fullDestRoot, out var availableBytes);
        if (!freeSpaceKnown)
        {
            // Network shares and some mount points cannot be queried: say so instead of silently skipping the check.
            warnings.Add("Free space on the destination could not be determined; the disk-space check was skipped.");
        }

        if (freeSpaceKnown &&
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
        var checkpointManifestPath = string.Empty;
        var successesSinceCheckpoint = 0;
        var checkpointClock = Stopwatch.StartNew();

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

                var packageIndex = i;
                Action<double, string>? onPackageProgress = progress is null
                    ? null
                    : (fraction, detail) => progress.Report(new DriverExtractionProgress
                    {
                        Percentage = (packageIndex + Math.Clamp(fraction, 0.0, 1.0)) / plannedPackages.Count * 100.0,
                        CurrentPackageName = pkg.DriverName,
                        ProcessedCount = packageIndex,
                        TotalCount = plannedPackages.Count,
                        SucceededCount = succeededCount,
                        FailedCount = failedCount,
                        SkippedCount = skippedCount,
                        Message = $"Extracting {pkg.DriverName} [{plan.CategoryFolder}] ({packageIndex + 1}/{plannedPackages.Count}): {detail}"
                    });

                var pkgResult = await ExtractSinglePackageAsync(
                    plan,
                    fullSourceWinDir,
                    isOnlineTarget,
                    request.VerifyExtractedFiles,
                    request.ExistingBehavior,
                    onPackageProgress,
                    cancellationToken).ConfigureAwait(false);

                results.Add(pkgResult);

                switch (pkgResult.Status)
                {
                    case OperationStatus.Success:
                        succeededCount++;
                        verifiedCount++;
                        totalBytesCopied += pkgResult.BytesCopied;
                        if (pkgResult.LongPathCount > 0)
                        {
                            warnings.Add(
                                $"{pkg.InfName}: {pkgResult.LongPathCount} file path(s) exceed {MaxSafePathLength} characters " +
                                $"(longest {pkgResult.MaxDestinationPathLength}); Explorer and some tools may not open them. " +
                                "Use a shorter destination path.");
                        }

                        if (pkgResult.MissingFiles.Count > 0)
                        {
                            warnings.Add($"{pkg.InfName}: {pkgResult.MissingFiles.Count} file(s) referenced by the INF were not found in the source.");
                        }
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

                // Incremental manifest: record finished packages while the run is still going, so a crash,
                // power loss or unplugged USB drive never leaves extracted packages without a record.
                if (pkgResult.Status == OperationStatus.Success)
                {
                    successesSinceCheckpoint++;
                    if (string.IsNullOrEmpty(checkpointManifestPath) ||
                        successesSinceCheckpoint >= ManifestCheckpointPackageInterval ||
                        checkpointClock.Elapsed >= ManifestCheckpointTimeInterval)
                    {
                        var checkpointPath = await TryWriteManifestAsync(
                            computerModel,
                            fullSourceWinDir,
                            isOnlineTarget,
                            backupRoot,
                            duplicatePackagesAvoided,
                            results,
                            warnings: null).ConfigureAwait(false);

                        if (!string.IsNullOrEmpty(checkpointPath))
                        {
                            checkpointManifestPath = checkpointPath;
                            successesSinceCheckpoint = 0;
                            checkpointClock.Restart();
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
            _logger.Information("Driver extraction cancelled after {Processed}/{Total} package(s).", results.Count, plannedPackages.Count);
        }

        // 7. Compute category breakdown & write Backup_Info/Manifest.json for extracted/recorded packages
        var categoryBreakdown = ComputeCategoryBreakdown(results);

        var associatedDevicesCount = results
            .Where(r => r.Status == OperationStatus.Success)
            .Sum(r => Math.Max(1, r.AssociatedDeviceDescriptions.Count));

        var manifestPath = string.Empty;
        if (results.Any(r => r.Status == OperationStatus.Success))
        {
            manifestPath = await TryWriteManifestAsync(
                computerModel,
                fullSourceWinDir,
                isOnlineTarget,
                backupRoot,
                duplicatePackagesAvoided,
                results,
                warnings).ConfigureAwait(false);

            // If the final write failed but an earlier checkpoint succeeded, the backup still has a manifest.
            if (string.IsNullOrEmpty(manifestPath))
            {
                manifestPath = checkpointManifestPath;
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
        Action<double, string>? onPackageProgress,
        CancellationToken cancellationToken)
    {
        var pkg = plan.Entry.Package;
        var destinationDirectory = plan.DestinationDirectory;
        var stagingDirectory = destinationDirectory + StagingSuffix;
        var replacedDirectory = destinationDirectory + ReplacedSuffix;
        var normalizedCategory = DriverBackupCategoryMapper.NormalizeBackupCategory(pkg.Category);

        // A DriverStore package is a self-contained folder: copying it does not depend on INF metadata,
        // so a metadata/parse failure during the scan must not block the extraction itself.
        var metadataIncomplete = false;
        if (pkg.Status == DriverPackageStatus.FailedAnalysis)
        {
            if (!CanExtractDespiteFailedAnalysis(pkg))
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

            metadataIncomplete = true;
        }

        // Repair the state left behind by a crash/unplug during a previous staged replacement.
        RecoverInterruptedReplacement(destinationDirectory, stagingDirectory, replacedDirectory);

        if (DirectoryHasExistingContent(destinationDirectory))
        {
            // Only skip a destination that really looks like a finished package; a half-copied leftover is re-extracted.
            if (existingBehavior == ExistingDestinationBehavior.SkipExisting &&
                IsCompletePackageDirectory(destinationDirectory))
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
                out var missingFiles,
                out var resolveError))
        {
            return BuildResult(
                plan,
                normalizedCategory,
                pkg.PackageLocation,
                OperationStatus.Failed,
                message: resolveError,
                missingFiles: missingFiles);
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
                message: $"Incomplete source package: declared catalog '{pkg.CatalogFile}' is missing.",
                missingFiles: missingFiles);
        }

        var exactPackageBytes = sourceFiles.Sum(f => f.Length);

        var longestPath = 0;
        var longPathCount = 0;
        foreach (var f in sourceFiles)
        {
            var length = destinationDirectory.Length + 1 + f.RelativeDestPath.Length;
            longestPath = Math.Max(longestPath, length);
            if (length > MaxSafePathLength)
            {
                longPathCount++;
            }
        }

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

        var expectations = new List<ExtractedFileExpectation>(sourceFiles.Count);
        long bytesCopied = 0;
        var filesDone = 0;
        var progressTotalBytes = Math.Max(1L, exactPackageBytes);
        var progressClock = Stopwatch.StartNew();

        try
        {
            // Everything is written into a staging folder first. The real destination is only touched
            // (atomically swapped) after the whole package has been copied AND verified, so a failure or
            // an unplugged USB drive can never leave a half-written / mixed old+new package behind.
            DeleteDirectoryRobust(stagingDirectory);
            Directory.CreateDirectory(stagingDirectory);

            foreach (var srcFile in sourceFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var stagedFilePath = Path.Combine(stagingDirectory, srcFile.RelativeDestPath);
                var stagedSubDir = Path.GetDirectoryName(stagedFilePath);
                if (!string.IsNullOrWhiteSpace(stagedSubDir))
                {
                    Directory.CreateDirectory(stagedSubDir);
                }

                var bytesBeforeFile = bytesCopied;
                var sourceSha256 = await CopyFileWithHashAsync(
                    srcFile.FullSourcePath,
                    stagedFilePath,
                    cancellationToken,
                    copiedInFile =>
                    {
                        if (onPackageProgress is null || progressClock.Elapsed < ByteProgressInterval)
                        {
                            return;
                        }

                        progressClock.Restart();
                        var done = bytesBeforeFile + copiedInFile;
                        onPackageProgress(
                            done / (double)progressTotalBytes * CopyPhaseProgressShare,
                            $"{FormatBytes(done)} / {FormatBytes(exactPackageBytes)}");
                    }).ConfigureAwait(false);

                bytesCopied += srcFile.Length;
                filesDone++;
                if (onPackageProgress is not null)
                {
                    progressClock.Restart();
                    onPackageProgress(
                        bytesCopied / (double)progressTotalBytes * CopyPhaseProgressShare,
                        $"{filesDone}/{sourceFiles.Count} files ({FormatBytes(bytesCopied)} / {FormatBytes(exactPackageBytes)})");
                }

                expectations.Add(new ExtractedFileExpectation(
                    srcFile.FullSourcePath,
                    stagedFilePath,
                    srcFile.RelativeDestPath,
                    srcFile.Length,
                    sourceSha256));
            }

            onPackageProgress?.Invoke(0.97, "verifying...");

            var verification = await _packageVerifier.VerifyAsync(
                expectations,
                expectCatalog,
                verifyExtractedFiles,
                cancellationToken).ConfigureAwait(false);

            if (!verification.IsValid)
            {
                DeleteDirectoryRobust(stagingDirectory);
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
                    message: verification.FailureReason,
                    missingFiles: missingFiles);
            }

            CommitStagedPackage(stagingDirectory, destinationDirectory, replacedDirectory);

            var message = verifyExtractedFiles
                ? $"Extracted and verified {expectations.Count} file(s) (SHA-256)."
                : $"Extracted and verified {expectations.Count} file(s) (Size & Manifest).";

            if (metadataIncomplete)
            {
                message += string.IsNullOrWhiteSpace(pkg.StatusReason)
                    ? " Package metadata could not be fully analyzed during scan."
                    : $" Package metadata could not be fully analyzed during scan ({pkg.StatusReason}).";
            }

            if (longPathCount > 0)
            {
                message += $" {longPathCount} destination path(s) exceed {MaxSafePathLength} characters (longest {longestPath}).";
            }

            if (missingFiles.Count > 0)
            {
                message += $" {missingFiles.Count} file(s) referenced by the INF were not found (may belong to other architectures): " +
                           string.Join(", ", missingFiles.Take(MaxMissingFilesListed)) +
                           (missingFiles.Count > MaxMissingFilesListed ? ", ..." : string.Empty);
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
                message: message,
                missingFiles: missingFiles,
                maxDestinationPathLength: longestPath,
                longPathCount: longPathCount);
        }
        catch (OperationCanceledException)
        {
            DeleteDirectoryRobust(stagingDirectory);
            throw;
        }
        catch (Exception ex)
        {
            DeleteDirectoryRobust(stagingDirectory);
            _logger.Warning("Failed extracting package {InfName} from {Source}: {Message}", pkg.InfName, resolvedSourceRoot, ex.Message);

            return BuildResult(
                plan,
                normalizedCategory,
                resolvedSourceRoot,
                OperationStatus.Failed,
                message: ex.Message,
                missingFiles: missingFiles);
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
        string message = "",
        IReadOnlyList<string>? missingFiles = null,
        int maxDestinationPathLength = 0,
        int longPathCount = 0)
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
            MissingFiles = missingFiles ?? Array.Empty<string>(),
            MaxDestinationPathLength = maxDestinationPathLength,
            LongPathCount = longPathCount,
            Message = message
        };
    }

    private static CategoryExtractionSummary[] ComputeCategoryBreakdown(IReadOnlyList<DriverPackageExtractionResult> results)
    {
        return results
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
    }

    /// <summary>
    /// Builds and writes Backup_Info/Manifest.json from the results gathered so far. Safe to call repeatedly:
    /// the writer merges with the existing manifest by package folder. Returns an empty path on failure;
    /// failures are only added to <paramref name="warnings"/> when a list is supplied (final write).
    /// </summary>
    private async Task<string> TryWriteManifestAsync(
        string computerModel,
        string sourceWindowsDirectory,
        bool isOnlineTarget,
        string backupRoot,
        int duplicatePackagesAvoided,
        IReadOnlyList<DriverPackageExtractionResult> results,
        List<string>? warnings)
    {
        try
        {
            var manifest = BuildManifest(
                computerModel,
                sourceWindowsDirectory,
                isOnlineTarget,
                backupRoot,
                duplicatePackagesAvoided,
                ComputeCategoryBreakdown(results),
                results);

            return await _manifestWriter.WriteManifestAsync(
                backupRoot,
                manifest,
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var manifestErr = $"Failed writing Backup_Info/Manifest.json: {ex.Message}";
            _logger.Warning(manifestErr);
            warnings?.Add(manifestErr);
            return string.Empty;
        }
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
            .Where(r => r.Status == OperationStatus.Success)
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
        out List<string> missingFiles,
        out string errorMessage)
    {
        files = new List<SourcePackageFile>();
        missingFiles = new List<string>();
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
                Path.Combine(sourceWindowsDirectory, "SysWOW64"),
                // Catalogs of installed packages live in the system CatRoot, not next to the INF.
                Path.Combine(sourceWindowsDirectory, "System32", "CatRoot", SystemCatRootGuid)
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

            var expectedReferenced = 0;
            var locatedReferenced = 0;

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

                expectedReferenced++;

                var foundPath = FindFileInSearchDirs(refName, searchDirs);
                if (!string.IsNullOrWhiteSpace(foundPath))
                {
                    files.Add(new SourcePackageFile(foundPath, refName, new FileInfo(foundPath).Length));
                    locatedReferenced++;
                }
                else
                {
                    // INF [SourceDisksFiles*] sections list files for every architecture, so a missing name is
                    // reported (not fatal) unless NOTHING the INF references could be located.
                    missingFiles.Add(refName);
                }
            }

            if (expectedReferenced > 0 && locatedReferenced == 0)
            {
                errorMessage =
                    $"Incomplete source package: none of the {expectedReferenced} file(s) referenced by '{Path.GetFileName(pkg.InfPath)}' " +
                    "could be located outside DriverStore; refusing to create an INF-only backup.";
                return false;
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

    /// <summary>
    /// Copies a file with a single read of the source, computing its SHA-256 on the fly, and forces the data
    /// to the physical medium (important for USB drives that may be unplugged right after completion).
    /// </summary>
    private static async Task<string> CopyFileWithHashAsync(
        string sourceFilePath,
        string destinationPath,
        CancellationToken cancellationToken,
        Action<long>? onBytesCopied = null)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(CopyBufferSize);

        try
        {
            await using var sourceStream = new FileStream(
                sourceFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            await using var destStream = new FileStream(
                destinationPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.Asynchronous);

            long copiedTotal = 0;
            int read;
            while ((read = await sourceStream.ReadAsync(buffer.AsMemory(0, CopyBufferSize), cancellationToken).ConfigureAwait(false)) > 0)
            {
                hasher.AppendData(buffer, 0, read);
                await destStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                copiedTotal += read;
                onBytesCopied?.Invoke(copiedTotal);
            }

            await destStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            destStream.Flush(flushToDisk: true);

            return Convert.ToHexString(hasher.GetHashAndReset());
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static bool CanExtractDespiteFailedAnalysis(DriverPackageInfo pkg)
    {
        if (!string.Equals(pkg.PackageSource, "DriverStore", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(pkg.PackageLocation))
        {
            return false;
        }

        try
        {
            return Directory.Exists(pkg.PackageLocation) &&
                   Directory.EnumerateFiles(pkg.PackageLocation, "*.inf", SearchOption.AllDirectories).Any();
        }
        catch
        {
            return false;
        }
    }

    private static bool IsCompletePackageDirectory(string directoryPath)
    {
        try
        {
            var hasInf = false;
            foreach (var file in Directory.EnumerateFiles(directoryPath, "*", SearchOption.AllDirectories))
            {
                if (file.EndsWith(LegacyTempPartSuffix, StringComparison.OrdinalIgnoreCase) ||
                    file.EndsWith(StagingSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (file.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
                {
                    hasInf = true;
                }
            }

            return hasInf;
        }
        catch
        {
            return false;
        }
    }

    private static void RecoverInterruptedReplacement(
        string destinationDirectory,
        string stagingDirectory,
        string replacedDirectory)
    {
        try
        {
            // Crash between "move old aside" and "move new into place": put the previous package back.
            if (!Directory.Exists(destinationDirectory) && Directory.Exists(replacedDirectory))
            {
                Directory.Move(replacedDirectory, destinationDirectory);
            }
            else
            {
                DeleteDirectoryRobust(replacedDirectory);
            }

            DeleteDirectoryRobust(stagingDirectory);
        }
        catch
        {
            // Best-effort recovery.
        }
    }

    private static void CommitStagedPackage(
        string stagingDirectory,
        string destinationDirectory,
        string replacedDirectory)
    {
        var parent = Path.GetDirectoryName(destinationDirectory);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }

        if (!Directory.Exists(destinationDirectory))
        {
            Directory.Move(stagingDirectory, destinationDirectory);
            return;
        }

        DeleteDirectoryRobust(replacedDirectory);
        Directory.Move(destinationDirectory, replacedDirectory);

        try
        {
            Directory.Move(stagingDirectory, destinationDirectory);
        }
        catch
        {
            if (!Directory.Exists(destinationDirectory) && Directory.Exists(replacedDirectory))
            {
                Directory.Move(replacedDirectory, destinationDirectory);
            }

            throw;
        }

        DeleteDirectoryRobust(replacedDirectory);
    }

    private static void DeleteDirectoryRobust(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var attrs = File.GetAttributes(file);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                    }
                }
                catch
                {
                    // Ignore per-file attribute failures; the recursive delete below reports real problems.
                }
            }

            Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static string ShortHash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value.ToLowerInvariant()));
        return Convert.ToHexString(bytes, 0, 4).ToLowerInvariant();
    }

    private static IReadOnlyList<DriverPackageInfo> SelectTargetPackages(DriverExtractionRequest request)
        => SelectTargetPackagesCore(request, out _);

    /// <summary>What the bulk-selection filters removed or could not verify, for user-visible warnings.</summary>
    private readonly record struct SelectionReport(
        int SkippedOlderVersions,
        int SkippedUnverifiedUsage,
        int SkippedInactive,
        int KeptWithUnknownUsage);

    private static IReadOnlyList<DriverPackageInfo> SelectTargetPackagesCore(
        DriverExtractionRequest request,
        out SelectionReport report)
    {
        report = default;

        if (request.Packages is null || request.Packages.Count == 0)
        {
            return Array.Empty<DriverPackageInfo>();
        }

        IEnumerable<DriverPackageInfo> candidates = request.Packages;

        if (request.ExcludeInboxPackages)
        {
            candidates = candidates.Where(p => !p.IsInbox);
        }

        if (request.Mode == DriverExtractionMode.ByCategory && request.CategoryFilter.HasValue)
        {
            var targetBucket = DriverBackupCategoryMapper.NormalizeBackupCategory(request.CategoryFilter.Value);
            candidates = candidates.Where(p => DriverBackupCategoryMapper.NormalizeBackupCategory(p.Category) == targetBucket);
        }

        var selected = candidates.ToList();

        // Never drop packages the user picked one by one; these options only trim bulk (All/ByCategory) selections.
        var isBulkSelection = request.Mode != DriverExtractionMode.Selected;
        var skippedInactive = 0;
        var keptUnknown = 0;

        if (request.ActiveDriversOnly && isBulkSelection)
        {
            var active = new List<DriverPackageInfo>(selected.Count);
            foreach (var package in selected)
            {
                if (package.IsInUse == true)
                {
                    active.Add(package);
                }
                else if (package.IsInUse is null)
                {
                    // Usage is unknown (offline Windows): never drop what we cannot judge.
                    active.Add(package);
                    keptUnknown++;
                }
                else
                {
                    skippedInactive++;
                }
            }

            selected = active;
        }

        var skippedOlder = 0;
        var skippedUnverified = 0;
        if (request.KeepLatestVersionOnly && isBulkSelection)
        {
            selected = SelectLatestVersions(selected, out skippedOlder, out skippedUnverified);
        }

        report = new SelectionReport(skippedOlder, skippedUnverified, skippedInactive, keptUnknown);
        return selected;
    }

    private readonly record struct VersionRank(DateTime Date, Version Version, bool IsKnown) : IComparable<VersionRank>
    {
        public int CompareTo(VersionRank other)
        {
            var byDate = Date.CompareTo(other.Date);
            return byDate != 0 ? byDate : Version.CompareTo(other.Version);
        }
    }

    private static VersionRank GetVersionRank(DriverPackageInfo pkg)
    {
        var hasDate = DateTime.TryParseExact(
            pkg.Date?.Trim(),
            "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,
            out var date);

        var hasVersion = Version.TryParse(pkg.Version?.Trim(), out var version);

        return new VersionRank(
            hasDate ? date : DateTime.MinValue,
            hasVersion && version is not null ? version : new Version(0, 0),
            hasDate || hasVersion);
    }

    /// <summary>
    /// Keeps the newest DriverStore package of each driver (same original INF, class, provider and architecture).
    /// Only packages that are strictly older than the newest one AND not bound to an installed device are dropped;
    /// equal or incomparable ones are kept.
    /// </summary>
    private static List<DriverPackageInfo> SelectLatestVersions(
        IReadOnlyList<DriverPackageInfo> packages,
        out int skippedCount,
        out int skippedWithUnverifiedUsage)
    {
        var groups = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < packages.Count; i++)
        {
            var p = packages[i];
            if (!string.Equals(p.PackageSource, "DriverStore", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(p.OriginalInfName))
            {
                continue;
            }

            var key = $"{p.OriginalInfName}|{p.ClassGuid}|{p.ProviderName}|{p.Architecture}";
            if (!groups.TryGetValue(key, out var indexes))
            {
                groups[key] = indexes = [];
            }

            indexes.Add(i);
        }

        var dropped = new HashSet<int>();
        foreach (var indexes in groups.Values.Where(g => g.Count > 1))
        {
            var ranks = indexes.Select(i => (Index: i, Rank: GetVersionRank(packages[i]))).ToList();
            if (ranks.All(r => !r.Rank.IsKnown))
            {
                continue; // nothing comparable: do not guess
            }

            var best = ranks.Max(r => r.Rank);
            foreach (var (index, rank) in ranks)
            {
                // A package an installed device is bound to is never dropped, even when a newer one exists.
                if (rank.CompareTo(best) < 0 && packages[index].IsInUse != true)
                {
                    dropped.Add(index);
                }
            }
        }

        skippedCount = dropped.Count;
        skippedWithUnverifiedUsage = dropped.Count(i => packages[i].IsInUse is null);
        return packages.Where((_, i) => !dropped.Contains(i)).ToList();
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

                // Suffix derives from the package identity (not iteration order) so the same package
                // always lands in the same folder across runs and selections.
                var stableSuffix = ShortHash($"{pkg.PackageLocation}|{pkg.InfPath}|{pkg.Id}");
                var uniqueDir = $"{candidateDir}_{suffixBase}_{stableSuffix}";
                var counter = 2;
                while (!allocatedPaths.Add(uniqueDir))
                {
                    uniqueDir = $"{candidateDir}_{suffixBase}_{stableSuffix}_{counter}";
                    counter++;
                }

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

        if (cleaned.Length > 80)
        {
            // Keep a hash of the full name so truncation can never create ambiguous folder names.
            return $"{cleaned[..64].TrimEnd('.', ' ')}_{ShortHash(cleaned)}";
        }

        return cleaned;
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

            // The driver name is only a fallback label for packages that carry no device description;
            // adding it next to real descriptions would inflate the "associated devices" count.
            var hasDeviceDescription = pkg.DeviceDescriptions.Any(d => !string.IsNullOrWhiteSpace(d));
            if (!hasDeviceDescription &&
                !string.IsNullOrWhiteSpace(pkg.DriverName) &&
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
