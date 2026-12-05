using System.Diagnostics;
using System.IO;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Read-only-source driver extraction engine supporting All, Selected, and By-Category extraction
/// for both live Windows and offline Windows installations with strict isolation and package verification.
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
    private readonly IAppLogger _logger;

    public DriverExtractionService(
        IOnlinePackageResolver onlinePackageResolver,
        IPackageIntegrityVerifier packageVerifier,
        IDiskSpaceProvider diskSpaceProvider,
        IAppLogger logger)
    {
        _onlinePackageResolver = onlinePackageResolver ?? throw new ArgumentNullException(nameof(onlinePackageResolver));
        _packageVerifier = packageVerifier ?? throw new ArgumentNullException(nameof(packageVerifier));
        _diskSpaceProvider = diskSpaceProvider ?? throw new ArgumentNullException(nameof(diskSpaceProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<string> DetectExistingConflicts(DriverExtractionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.DestinationRoot))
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
        var planned = PlanDestinations(selectedPackages, fullDestRoot, request.PreservePackageStructure);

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

        // 3. Select packages according to mode (All / Selected / ByCategory)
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

        // 4. Pre-flight disk space check before creating folders or copying files
        var estimatedRequiredBytes = targetPackages.Sum(p => Math.Max(0L, p.SizeBytes));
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
                TotalRequested = targetPackages.Count,
                FailedCount = targetPackages.Count,
                Elapsed = stopwatch.Elapsed,
                SummaryMessage = spaceMsg,
                Errors = [spaceMsg]
            };
        }

        // 5. Ensure destination root folder exists
        try
        {
            Directory.CreateDirectory(fullDestRoot);
        }
        catch (Exception ex)
        {
            var createRootMsg = $"Unable to create destination folder '{fullDestRoot}': {ex.Message}";
            _logger.Error(ex, "Failed creating destination root {DestinationRoot}.", fullDestRoot);
            return new DriverExtractionResult
            {
                Status = OperationStatus.Failed,
                IsOnlineTarget = isOnlineTarget,
                DestinationRoot = fullDestRoot,
                TotalRequested = targetPackages.Count,
                FailedCount = targetPackages.Count,
                Elapsed = stopwatch.Elapsed,
                SummaryMessage = createRootMsg,
                Errors = [createRootMsg]
            };
        }

        // 6. Plan deterministic, collision-free destination directories
        var plannedPackages = PlanDestinations(targetPackages, fullDestRoot, request.PreservePackageStructure);

        var results = new List<DriverPackageExtractionResult>(plannedPackages.Count);
        var succeededCount = 0;
        var failedCount = 0;
        var skippedCount = 0;
        long totalBytesCopied = 0;
        var wasCancelled = false;

        _logger.Information(
            "Starting driver extraction ({Mode}, {TargetMode}): {Count} package(s) -> {DestRoot}",
            request.Mode,
            isOnlineTarget ? "Online" : "Offline",
            plannedPackages.Count,
            fullDestRoot);

        try
        {
            for (var i = 0; i < plannedPackages.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var plan = plannedPackages[i];
                var pkg = plan.Package;

                progress?.Report(new DriverExtractionProgress
                {
                    Percentage = (double)i / plannedPackages.Count * 100.0,
                    CurrentPackageName = pkg.DriverName,
                    ProcessedCount = i,
                    TotalCount = plannedPackages.Count,
                    SucceededCount = succeededCount,
                    FailedCount = failedCount,
                    SkippedCount = skippedCount,
                    Message = $"Extracting {pkg.DriverName} ({i + 1}/{plannedPackages.Count})..."
                });

                var pkgResult = await ExtractSinglePackageAsync(
                    pkg,
                    plan.DestinationDirectory,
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
                        totalBytesCopied += pkgResult.BytesCopied;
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

        stopwatch.Stop();

        var overallStatus = DetermineOverallStatus(
            wasCancelled,
            plannedPackages.Count,
            succeededCount,
            failedCount,
            skippedCount);

        var summaryMessage = wasCancelled
            ? $"Extraction cancelled. Succeeded: {succeededCount}, Failed: {failedCount}, Skipped: {skippedCount}."
            : $"Extraction complete: {succeededCount} succeeded, {failedCount} failed, {skippedCount} skipped ({FormatBytes(totalBytesCopied)}).";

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
            "Driver extraction finished ({Status}): Succeeded={Succeeded}, Failed={Failed}, Skipped={Skipped}, Bytes={Bytes}, Elapsed={Elapsed}",
            overallStatus,
            succeededCount,
            failedCount,
            skippedCount,
            totalBytesCopied,
            stopwatch.Elapsed);

        return new DriverExtractionResult
        {
            Status = overallStatus,
            IsOnlineTarget = isOnlineTarget,
            DestinationRoot = fullDestRoot,
            TotalRequested = plannedPackages.Count,
            SucceededCount = succeededCount,
            FailedCount = failedCount,
            SkippedCount = skippedCount,
            TotalBytesCopied = totalBytesCopied,
            Elapsed = stopwatch.Elapsed,
            WasCancelled = wasCancelled,
            SummaryMessage = summaryMessage,
            PackageResults = results,
            Warnings = warnings,
            Errors = errors
        };
    }

    private async Task<DriverPackageExtractionResult> ExtractSinglePackageAsync(
        DriverPackageInfo pkg,
        string destinationDirectory,
        string sourceWindowsDirectory,
        bool isOnlineTarget,
        bool verifyExtractedFiles,
        ExistingDestinationBehavior existingBehavior,
        CancellationToken cancellationToken)
    {
        if (pkg.Status == DriverPackageStatus.FailedAnalysis)
        {
            return new DriverPackageExtractionResult
            {
                PackageId = pkg.Id,
                DriverName = pkg.DriverName,
                InfName = pkg.InfName,
                SourcePath = pkg.PackageLocation,
                DestinationPath = destinationDirectory,
                Status = OperationStatus.Skipped,
                Message = string.IsNullOrWhiteSpace(pkg.StatusReason)
                    ? "Skipped package that failed analysis during scan."
                    : $"Skipped: {pkg.StatusReason}"
            };
        }

        // Check existing destination policy before touching disk
        if (DirectoryHasExistingContent(destinationDirectory))
        {
            if (existingBehavior == ExistingDestinationBehavior.SkipExisting)
            {
                return new DriverPackageExtractionResult
                {
                    PackageId = pkg.Id,
                    DriverName = pkg.DriverName,
                    InfName = pkg.InfName,
                    SourcePath = pkg.PackageLocation,
                    DestinationPath = destinationDirectory,
                    Status = OperationStatus.Skipped,
                    Message = "Destination already exists; skipped."
                };
            }

            if (existingBehavior == ExistingDestinationBehavior.FailIfExists)
            {
                return new DriverPackageExtractionResult
                {
                    PackageId = pkg.Id,
                    DriverName = pkg.DriverName,
                    InfName = pkg.InfName,
                    SourcePath = pkg.PackageLocation,
                    DestinationPath = destinationDirectory,
                    Status = OperationStatus.Failed,
                    Message = "Destination already exists and overwrite was not confirmed."
                };
            }
        }

        // Resolve source files strictly read-only, keeping Online and Offline workflows isolated
        if (!TryResolvePackageSourceFiles(
                pkg,
                sourceWindowsDirectory,
                isOnlineTarget,
                out var resolvedSourceRoot,
                out var sourceFiles,
                out var resolveError))
        {
            return new DriverPackageExtractionResult
            {
                PackageId = pkg.Id,
                DriverName = pkg.DriverName,
                InfName = pkg.InfName,
                SourcePath = pkg.PackageLocation,
                DestinationPath = destinationDirectory,
                Status = OperationStatus.Failed,
                Message = resolveError
            };
        }

        var expectCatalog = !string.IsNullOrWhiteSpace(pkg.CatalogFile) ||
                            sourceFiles.Any(f => f.RelativeDestPath.EndsWith(".cat", StringComparison.OrdinalIgnoreCase));

        if (expectCatalog && !sourceFiles.Any(f => f.RelativeDestPath.EndsWith(".cat", StringComparison.OrdinalIgnoreCase)))
        {
            return new DriverPackageExtractionResult
            {
                PackageId = pkg.Id,
                DriverName = pkg.DriverName,
                InfName = pkg.InfName,
                SourcePath = resolvedSourceRoot,
                DestinationPath = destinationDirectory,
                Status = OperationStatus.VerificationFailed,
                Message = $"Incomplete source package: declared catalog '{pkg.CatalogFile}' is missing."
            };
        }

        // Check free disk space for this package accurately before copying
        var exactPackageBytes = sourceFiles.Sum(f => f.Length);
        if (_diskSpaceProvider.TryGetAvailableFreeSpace(destinationDirectory, out var freeBytes) &&
            freeBytes < exactPackageBytes)
        {
            return new DriverPackageExtractionResult
            {
                PackageId = pkg.Id,
                DriverName = pkg.DriverName,
                InfName = pkg.InfName,
                SourcePath = resolvedSourceRoot,
                DestinationPath = destinationDirectory,
                Status = OperationStatus.Failed,
                Message = $"Insufficient disk space for package ({FormatBytes(exactPackageBytes)} required, {FormatBytes(freeBytes)} available)."
            };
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
                expectations.Add(new ExtractedFileExpectation(srcFile.FullSourcePath, destFilePath, srcFile.Length));
            }

            var verification = await _packageVerifier.VerifyAsync(
                expectations,
                expectCatalog,
                verifyExtractedFiles,
                cancellationToken).ConfigureAwait(false);

            if (!verification.IsValid)
            {
                CleanupIncompletePackage(destinationDirectory, createdNewPackageDir, tempFilesCreated);
                return new DriverPackageExtractionResult
                {
                    PackageId = pkg.Id,
                    DriverName = pkg.DriverName,
                    InfName = pkg.InfName,
                    SourcePath = resolvedSourceRoot,
                    DestinationPath = destinationDirectory,
                    Status = OperationStatus.VerificationFailed,
                    FilesCopied = expectations.Count,
                    BytesCopied = bytesCopied,
                    VerifiedInfPresent = verification.VerifiedInfPresent,
                    VerifiedCatPresent = verification.VerifiedCatPresent,
                    VerifiedSysCount = verification.VerifiedSysCount,
                    Sha256Verified = verification.Sha256Verified,
                    Message = verification.FailureReason
                };
            }

            return new DriverPackageExtractionResult
            {
                PackageId = pkg.Id,
                DriverName = pkg.DriverName,
                InfName = pkg.InfName,
                SourcePath = resolvedSourceRoot,
                DestinationPath = destinationDirectory,
                Status = OperationStatus.Success,
                FilesCopied = expectations.Count,
                BytesCopied = bytesCopied,
                VerifiedInfPresent = verification.VerifiedInfPresent,
                VerifiedCatPresent = verification.VerifiedCatPresent,
                VerifiedSysCount = verification.VerifiedSysCount,
                Sha256Verified = verification.Sha256Verified,
                Message = verifyExtractedFiles
                    ? $"Extracted and verified {expectations.Count} file(s) (SHA-256)."
                    : $"Extracted and verified {expectations.Count} file(s) (Size & Manifest)."
            };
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

            return new DriverPackageExtractionResult
            {
                PackageId = pkg.Id,
                DriverName = pkg.DriverName,
                InfName = pkg.InfName,
                SourcePath = resolvedSourceRoot,
                DestinationPath = destinationDirectory,
                Status = OperationStatus.Failed,
                Message = ex.Message
            };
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

        // Case A: Complete DriverStore package folder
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

        // Case B: Standalone Windows\INF package (resolve INF + catalog + referenced binaries inside target Windows only)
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

        return request.Mode switch
        {
            DriverExtractionMode.ByCategory when request.CategoryFilter.HasValue =>
                request.Packages.Where(p => p.Category == request.CategoryFilter.Value).ToArray(),
            _ => request.Packages
        };
    }

    private static List<PlannedPackageDestination> PlanDestinations(
        IReadOnlyList<DriverPackageInfo> packages,
        string fullDestRoot,
        bool preservePackageStructure)
    {
        var planned = new List<PlannedPackageDestination>(packages.Count);
        var allocatedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pkg in packages)
        {
            var baseFolderName = DeterminePackageFolderName(pkg);

            string candidateDir;
            if (preservePackageStructure)
            {
                var manufacturerSeg = SanitizePathSegment(
                    string.IsNullOrWhiteSpace(pkg.ManufacturerName) || pkg.ManufacturerName == "Unavailable"
                        ? pkg.ProviderName
                        : pkg.ManufacturerName,
                    "Unknown_Manufacturer");
                var categorySeg = SanitizePathSegment(pkg.Category.ToString(), "Other");
                candidateDir = Path.Combine(fullDestRoot, manufacturerSeg, categorySeg, baseFolderName);
            }
            else
            {
                candidateDir = Path.Combine(fullDestRoot, baseFolderName);
            }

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

            planned.Add(new PlannedPackageDestination(pkg, candidateDir));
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

    private sealed record PlannedPackageDestination(DriverPackageInfo Package, string DestinationDirectory);
    private sealed record SourcePackageFile(string FullSourcePath, string RelativeDestPath, long Length);
}
