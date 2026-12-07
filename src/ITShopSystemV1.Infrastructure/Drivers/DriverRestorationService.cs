using System.Diagnostics;
using System.IO;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Orchestrates Phase 6 backup discovery/validation, target Windows compatibility evaluation,
/// and safe online (PnPUtil) or offline (DISM) driver package restoration.
/// </summary>
public sealed class DriverRestorationService : IDriverRestorationService
{
    private readonly IDriverBackupReader _backupReader;
    private readonly IDriverCompatibilityChecker _compatibilityChecker;
    private readonly IDriverInstallCommandExecutor _commandExecutor;
    private readonly IDiskSpaceProvider _diskSpaceProvider;
    private readonly IAppLogger _logger;

    public DriverRestorationService(
        IDriverBackupReader backupReader,
        IDriverCompatibilityChecker compatibilityChecker,
        IDriverInstallCommandExecutor commandExecutor,
        IDiskSpaceProvider diskSpaceProvider,
        IAppLogger logger)
    {
        _backupReader = backupReader ?? throw new ArgumentNullException(nameof(backupReader));
        _compatibilityChecker = compatibilityChecker ?? throw new ArgumentNullException(nameof(compatibilityChecker));
        _commandExecutor = commandExecutor ?? throw new ArgumentNullException(nameof(commandExecutor));
        _diskSpaceProvider = diskSpaceProvider ?? throw new ArgumentNullException(nameof(diskSpaceProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<DriverBackupDiscoveryResult> DiscoverAndValidateBackupAsync(
        string backupDirectoryPath,
        bool verifySha256 = true,
        CancellationToken cancellationToken = default)
    {
        return _backupReader.ReadAndValidateAsync(backupDirectoryPath, verifySha256, cancellationToken);
    }

    public IReadOnlyList<DriverRestorationPackagePreview> EvaluateCompatibility(
        DriverBackupDiscoveryResult backup,
        WindowsInstallation targetWindows,
        IReadOnlyList<DriverPackageInfo>? existingInstalledPackages = null)
    {
        ArgumentNullException.ThrowIfNull(backup);
        ArgumentNullException.ThrowIfNull(targetWindows);

        return backup.Packages
            .Select(pkg => new DriverRestorationPackagePreview
            {
                Package = pkg,
                Compatibility = _compatibilityChecker.Evaluate(pkg, targetWindows, existingInstalledPackages)
            })
            .ToArray();
    }

    public async Task<DriverRestorationResult> RestoreDriversAsync(
        DriverRestorationOptions options,
        IProgress<DriverRestorationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var startedUtc = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var warnings = new List<string>();
        var errors = new List<string>();

        if (options.TargetWindows is null ||
            !options.TargetWindows.IsUsable ||
            string.IsNullOrWhiteSpace(options.TargetWindows.SystemInfo.WindowsDirectory) ||
            !Directory.Exists(options.TargetWindows.SystemInfo.WindowsDirectory))
        {
            const string msg = "Target Windows installation is invalid or inaccessible.";
            return FailedResult(options, startedUtc, stopwatch.Elapsed, msg);
        }

        var isOnlineTarget = options.TargetWindows.IsCurrentWindows;
        var windowsDir = Path.GetFullPath(options.TargetWindows.SystemInfo.WindowsDirectory.TrimEnd('\\', '/'));
        var offlineImageRoot = string.Empty;

        if (!isOnlineTarget)
        {
            offlineImageRoot = Directory.GetParent(windowsDir)?.FullName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(offlineImageRoot) || !Directory.Exists(offlineImageRoot))
            {
                var msg = $"Unable to determine offline Windows image root for '{windowsDir}'.";
                return FailedResult(options, startedUtc, stopwatch.Elapsed, msg);
            }

            if (IsSameAsLiveHostWindows(windowsDir))
            {
                var msg = $"Safety abort: '{windowsDir}' points to the currently running Windows directory. Refusing offline servicing against live OS.";
                return FailedResult(options, startedUtc, stopwatch.Elapsed, msg);
            }

            if (!Directory.Exists(Path.Combine(windowsDir, "System32")))
            {
                var msg = $"Offline Windows directory '{windowsDir}' is missing System32.";
                return FailedResult(options, startedUtc, stopwatch.Elapsed, msg);
            }
        }

        var methodSummary = isOnlineTarget
            ? "PnPUtil (pnputil.exe /add-driver /install)"
            : $"DISM Offline Servicing (/Image:{offlineImageRoot} /Add-Driver)";

        // Discover & validate backup (re-verifying SHA-256 when requested)
        var discovery = await _backupReader
            .ReadAndValidateAsync(options.BackupRootPath, options.RequireSha256Verification, cancellationToken)
            .ConfigureAwait(false);

        if (discovery.Packages.Count == 0)
        {
            var msg = string.IsNullOrWhiteSpace(discovery.ValidationSummary)
                ? "No driver packages were found in the selected backup."
                : discovery.ValidationSummary;
            return FailedResult(options, startedUtc, stopwatch.Elapsed, msg);
        }

        foreach (var w in discovery.Warnings)
        {
            warnings.Add(w);
        }

        var candidatePackages = SelectPackages(discovery.Packages, options);
        var uniquePackages = DeduplicatePackages(candidatePackages);

        if (uniquePackages.Count == 0)
        {
            stopwatch.Stop();
            const string skippedMsg = "No backup driver packages matched the requested restoration selection.";
            return new DriverRestorationResult
            {
                Mode = options.Mode,
                OverallStatus = OperationStatus.Skipped,
                IsOnlineTarget = isOnlineTarget,
                BackupRootPath = discovery.BackupRootPath,
                TargetWindowsPath = windowsDir,
                RestorationMethodSummary = methodSummary,
                StartedUtc = startedUtc,
                CompletedUtc = DateTimeOffset.UtcNow,
                Elapsed = stopwatch.Elapsed,
                SummaryMessage = skippedMsg,
                Warnings = [skippedMsg]
            };
        }

        // Pre-flight disk space check on target Windows drive
        var requiredBytes = uniquePackages.Sum(p => Math.Max(0L, p.SizeBytes));
        if (_diskSpaceProvider.TryGetAvailableFreeSpace(windowsDir, out var freeBytes) &&
            requiredBytes > 0 &&
            freeBytes < requiredBytes)
        {
            var msg = $"Insufficient disk space on target Windows volume '{windowsDir}': need ~{FormatBytes(requiredBytes)}, available {FormatBytes(freeBytes)}.";
            return FailedResult(options, startedUtc, stopwatch.Elapsed, msg, discovery.BackupRootPath, methodSummary);
        }

        var results = new List<DriverPackageRestorationResult>(uniquePackages.Count);
        var installedCount = 0;
        var addedOfflineCount = 0;
        var skippedCount = 0;
        var failedCount = 0;
        var attentionCount = 0;
        var wasCancelled = false;

        _logger.Information(
            "Starting Phase 6 driver restoration ({Mode}, {TargetMode}, Method={Method}): {Count} unique package(s) -> {Target}",
            options.Mode,
            isOnlineTarget ? "Online" : "Offline",
            methodSummary,
            uniquePackages.Count,
            windowsDir);

        try
        {
            for (var i = 0; i < uniquePackages.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var pkg = uniquePackages[i];
                var pkgStart = DateTimeOffset.UtcNow;

                progress?.Report(new DriverRestorationProgress
                {
                    Percentage = (double)i / uniquePackages.Count * 100.0,
                    CurrentPackageName = pkg.DriverName,
                    CurrentStatus = DriverPackageRestorationStatus.Validating,
                    ProcessedCount = i,
                    TotalCount = uniquePackages.Count,
                    InstalledCount = installedCount,
                    AddedOfflineCount = addedOfflineCount,
                    SkippedCount = skippedCount,
                    FailedCount = failedCount,
                    RequiresAttentionCount = attentionCount,
                    Message = $"Validating {pkg.DriverName} ({pkg.OriginalInf}) [{i + 1}/{uniquePackages.Count}]..."
                });

                var evaluation = _compatibilityChecker.Evaluate(
                    pkg,
                    options.TargetWindows,
                    options.ExistingInstalledPackages);

                if (!pkg.IsValidForRestoration || string.IsNullOrWhiteSpace(pkg.InfPath) || !File.Exists(pkg.InfPath))
                {
                    var errText = pkg.ValidationErrors.Count > 0
                        ? string.Join("; ", pkg.ValidationErrors)
                        : $"Missing or invalid INF package '{pkg.OriginalInf}'.";
                    failedCount++;
                    errors.Add($"{pkg.OriginalInf}: {errText}");
                    results.Add(new DriverPackageRestorationResult
                    {
                        PackageId = pkg.PackageId,
                        PackageName = pkg.DriverName,
                        OriginalInf = pkg.OriginalInf,
                        Category = pkg.Category,
                        CategoryFolder = pkg.CategoryFolder,
                        TargetWindowsPath = windowsDir,
                        IsOnlineTarget = isOnlineTarget,
                        RestorationMethod = methodSummary,
                        StartedUtc = pkgStart,
                        CompletedUtc = DateTimeOffset.UtcNow,
                        CompatibilityStatus = evaluation.Status,
                        Status = DriverPackageRestorationStatus.Failed,
                        ErrorDetails = errText,
                        Warnings = pkg.ValidationWarnings
                    });
                    continue;
                }

                if (!evaluation.IsEligible || evaluation.Status == DriverCompatibilityStatus.Incompatible)
                {
                    var skipReason = evaluation.BlockingReasons.Count > 0
                        ? string.Join("; ", evaluation.BlockingReasons)
                        : evaluation.Summary;
                    skippedCount++;
                    warnings.Add($"{pkg.OriginalInf}: Skipped incompatible package ({skipReason}).");
                    results.Add(new DriverPackageRestorationResult
                    {
                        PackageId = pkg.PackageId,
                        PackageName = pkg.DriverName,
                        OriginalInf = pkg.OriginalInf,
                        Category = pkg.Category,
                        CategoryFolder = pkg.CategoryFolder,
                        TargetWindowsPath = windowsDir,
                        IsOnlineTarget = isOnlineTarget,
                        RestorationMethod = methodSummary,
                        StartedUtc = pkgStart,
                        CompletedUtc = DateTimeOffset.UtcNow,
                        CompatibilityStatus = evaluation.Status,
                        Status = DriverPackageRestorationStatus.Skipped,
                        ApiResultText = $"Skipped: {skipReason}",
                        Warnings = evaluation.Warnings
                    });
                    continue;
                }

                if (options.SkipOlderDrivers && evaluation.IsOlderThanInstalled)
                {
                    var downgradeMsg = $"Skipped older driver ({pkg.Version}) to prevent downgrading installed version ({evaluation.ExistingInstalledVersion}).";
                    skippedCount++;
                    warnings.Add($"{pkg.OriginalInf}: {downgradeMsg}");
                    results.Add(new DriverPackageRestorationResult
                    {
                        PackageId = pkg.PackageId,
                        PackageName = pkg.DriverName,
                        OriginalInf = pkg.OriginalInf,
                        Category = pkg.Category,
                        CategoryFolder = pkg.CategoryFolder,
                        TargetWindowsPath = windowsDir,
                        IsOnlineTarget = isOnlineTarget,
                        RestorationMethod = methodSummary,
                        StartedUtc = pkgStart,
                        CompletedUtc = DateTimeOffset.UtcNow,
                        CompatibilityStatus = evaluation.Status,
                        Status = DriverPackageRestorationStatus.Skipped,
                        ApiResultText = downgradeMsg,
                        Warnings = evaluation.Warnings
                    });
                    continue;
                }

                if (options.SkipUnsignedOrInvalid && IsExplicitlyUnsignedOrMissingCatalog(pkg.DigitalSignature))
                {
                    var sigMsg = $"Requires attention: signature status '{pkg.DigitalSignature}'. Signature enforcement is never bypassed.";
                    attentionCount++;
                    warnings.Add($"{pkg.OriginalInf}: {sigMsg}");
                    results.Add(new DriverPackageRestorationResult
                    {
                        PackageId = pkg.PackageId,
                        PackageName = pkg.DriverName,
                        OriginalInf = pkg.OriginalInf,
                        Category = pkg.Category,
                        CategoryFolder = pkg.CategoryFolder,
                        TargetWindowsPath = windowsDir,
                        IsOnlineTarget = isOnlineTarget,
                        RestorationMethod = methodSummary,
                        StartedUtc = pkgStart,
                        CompletedUtc = DateTimeOffset.UtcNow,
                        CompatibilityStatus = evaluation.Status,
                        Status = DriverPackageRestorationStatus.RequiresAttention,
                        ApiResultText = sigMsg,
                        Warnings = evaluation.Warnings
                    });
                    continue;
                }

                progress?.Report(new DriverRestorationProgress
                {
                    Percentage = (double)i / uniquePackages.Count * 100.0,
                    CurrentPackageName = pkg.DriverName,
                    CurrentStatus = DriverPackageRestorationStatus.Installing,
                    ProcessedCount = i,
                    TotalCount = uniquePackages.Count,
                    InstalledCount = installedCount,
                    AddedOfflineCount = addedOfflineCount,
                    SkippedCount = skippedCount,
                    FailedCount = failedCount,
                    RequiresAttentionCount = attentionCount,
                    Message = isOnlineTarget
                        ? $"Installing {pkg.DriverName} ({pkg.OriginalInf}) via PnPUtil..."
                        : $"Adding {pkg.DriverName} ({pkg.OriginalInf}) to offline image via DISM..."
                });

                var outcome = isOnlineTarget
                    ? await _commandExecutor.InstallOnlinePackageAsync(pkg.InfPath, cancellationToken).ConfigureAwait(false)
                    : await _commandExecutor.AddOfflinePackageAsync(offlineImageRoot, pkg.InfPath, cancellationToken).ConfigureAwait(false);

                var mergedWarnings = evaluation.Warnings.Concat(outcome.Warnings).Distinct().ToArray();

                switch (outcome.Status)
                {
                    case DriverPackageRestorationStatus.Installed:
                        installedCount++;
                        break;
                    case DriverPackageRestorationStatus.AddedToOfflineImage:
                        addedOfflineCount++;
                        break;
                    case DriverPackageRestorationStatus.Skipped:
                        skippedCount++;
                        break;
                    case DriverPackageRestorationStatus.RequiresAttention:
                        attentionCount++;
                        if (!string.IsNullOrWhiteSpace(outcome.ErrorText))
                        {
                            warnings.Add($"{pkg.OriginalInf}: {outcome.ErrorText}");
                        }
                        break;
                    default:
                        failedCount++;
                        if (!string.IsNullOrWhiteSpace(outcome.ErrorText))
                        {
                            errors.Add($"{pkg.OriginalInf}: {outcome.ErrorText}");
                        }
                        break;
                }

                results.Add(new DriverPackageRestorationResult
                {
                    PackageId = pkg.PackageId,
                    PackageName = pkg.DriverName,
                    OriginalInf = pkg.OriginalInf,
                    Category = pkg.Category,
                    CategoryFolder = pkg.CategoryFolder,
                    TargetWindowsPath = windowsDir,
                    IsOnlineTarget = isOnlineTarget,
                    RestorationMethod = outcome.Method,
                    StartedUtc = pkgStart,
                    CompletedUtc = DateTimeOffset.UtcNow,
                    WindowsExitCode = outcome.ExitCode,
                    ApiResultText = outcome.OutputText,
                    CompatibilityStatus = evaluation.Status,
                    Status = outcome.Status,
                    ErrorDetails = outcome.ErrorText,
                    Warnings = mergedWarnings
                });
            }
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
            _logger.Information("Driver restoration cancelled after {Processed}/{Total} package(s).", results.Count, uniquePackages.Count);
        }

        stopwatch.Stop();
        var completedUtc = DateTimeOffset.UtcNow;

        var succeededTotal = installedCount + addedOfflineCount;
        var overallStatus = wasCancelled
            ? OperationStatus.Cancelled
            : DetermineOverallStatus(uniquePackages.Count, succeededTotal, failedCount, attentionCount, skippedCount);

        var summaryMessage = wasCancelled
            ? $"Restoration cancelled after {results.Count}/{uniquePackages.Count} package(s)."
            : isOnlineTarget
                ? $"Restoration finished: {installedCount} installed, {skippedCount} skipped, {attentionCount} attention, {failedCount} failed."
                : $"Offline image servicing finished: {addedOfflineCount} added to offline image, {skippedCount} skipped, {attentionCount} attention, {failedCount} failed.";

        progress?.Report(new DriverRestorationProgress
        {
            Percentage = wasCancelled ? (double)results.Count / uniquePackages.Count * 100.0 : 100.0,
            CurrentPackageName = string.Empty,
            CurrentStatus = wasCancelled ? DriverPackageRestorationStatus.Cancelled : DriverPackageRestorationStatus.Pending,
            ProcessedCount = results.Count,
            TotalCount = uniquePackages.Count,
            InstalledCount = installedCount,
            AddedOfflineCount = addedOfflineCount,
            SkippedCount = skippedCount,
            FailedCount = failedCount,
            RequiresAttentionCount = attentionCount,
            Message = summaryMessage
        });

        return new DriverRestorationResult
        {
            Mode = options.Mode,
            OverallStatus = overallStatus,
            IsOnlineTarget = isOnlineTarget,
            BackupRootPath = discovery.BackupRootPath,
            TargetWindowsPath = windowsDir,
            RestorationMethodSummary = methodSummary,
            StartedUtc = startedUtc,
            CompletedUtc = completedUtc,
            Elapsed = stopwatch.Elapsed,
            WasCancelled = wasCancelled,
            TotalSelected = uniquePackages.Count,
            InstalledCount = installedCount,
            AddedToOfflineImageCount = addedOfflineCount,
            SkippedCount = skippedCount,
            FailedCount = failedCount,
            RequiresAttentionCount = attentionCount,
            SummaryMessage = summaryMessage,
            PackageResults = results,
            Warnings = warnings,
            Errors = errors
        };
    }

    private static IReadOnlyList<BackupDiscoveryPackage> SelectPackages(
        IReadOnlyList<BackupDiscoveryPackage> discovered,
        DriverRestorationOptions options)
    {
        switch (options.Mode)
        {
            case DriverRestorationMode.Selected:
            {
                if (options.SelectedPackages.Count == 0)
                {
                    return Array.Empty<BackupDiscoveryPackage>();
                }

                var selectedIds = new HashSet<string>(
                    options.SelectedPackages.Select(p => p.PackageId),
                    StringComparer.OrdinalIgnoreCase);

                var matched = discovered.Where(d => selectedIds.Contains(d.PackageId)).ToList();
                return matched.Count > 0 ? matched : options.SelectedPackages;
            }

            case DriverRestorationMode.ByCategory when options.CategoryFilter.HasValue:
            {
                var targetBucket = DriverBackupCategoryMapper.NormalizeBackupCategory(options.CategoryFilter.Value);
                return discovered
                    .Where(p => DriverBackupCategoryMapper.NormalizeBackupCategory(p.Category) == targetBucket)
                    .ToArray();
            }

            case DriverRestorationMode.ByDevice when !string.IsNullOrWhiteSpace(options.DeviceSearchFilter):
            {
                var query = options.DeviceSearchFilter.Trim();
                return discovered
                    .Where(p =>
                        p.DriverName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        p.OriginalInf.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        p.AssociatedDeviceDescriptions.Any(d => d.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                        p.AssociatedHardwareIds.Any(h => h.Contains(query, StringComparison.OrdinalIgnoreCase)))
                    .ToArray();
            }

            default:
                return discovered;
        }
    }

    private static List<BackupDiscoveryPackage> DeduplicatePackages(IReadOnlyList<BackupDiscoveryPackage> packages)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unique = new List<BackupDiscoveryPackage>(packages.Count);

        foreach (var pkg in packages)
        {
            var key = !string.IsNullOrWhiteSpace(pkg.FullPackagePath)
                ? $"path:{pkg.FullPackagePath.TrimEnd('\\', '/')}"
                : (!string.IsNullOrWhiteSpace(pkg.InfPath)
                    ? $"inf:{pkg.InfPath}"
                    : $"id:{pkg.PackageId}");

            if (seen.Add(key))
            {
                unique.Add(pkg);
            }
        }

        return unique;
    }

    private static bool IsExplicitlyUnsignedOrMissingCatalog(string digitalSignature)
    {
        if (string.IsNullOrWhiteSpace(digitalSignature))
        {
            return false;
        }

        return digitalSignature.Contains("Unsigned", StringComparison.OrdinalIgnoreCase) ||
               digitalSignature.Contains("No Catalog", StringComparison.OrdinalIgnoreCase) ||
               digitalSignature.Contains("Catalog Missing", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSameAsLiveHostWindows(string offlineWindowsDir)
    {
        try
        {
            var hostWin = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (string.IsNullOrWhiteSpace(hostWin))
            {
                return false;
            }

            return string.Equals(
                Path.GetFullPath(offlineWindowsDir).TrimEnd('\\', '/'),
                Path.GetFullPath(hostWin).TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static OperationStatus DetermineOverallStatus(
        int total,
        int succeeded,
        int failed,
        int attention,
        int skipped)
    {
        if (total == 0 || skipped == total)
        {
            return OperationStatus.Skipped;
        }

        if (succeeded > 0 && failed == 0 && attention == 0)
        {
            return OperationStatus.Success;
        }

        if (succeeded > 0)
        {
            return OperationStatus.PartialSuccess;
        }

        return OperationStatus.Failed;
    }

    private static DriverRestorationResult FailedResult(
        DriverRestorationOptions options,
        DateTimeOffset startedUtc,
        TimeSpan elapsed,
        string errorMessage,
        string? backupRoot = null,
        string? methodSummary = null) => new()
        {
            OverallStatus = OperationStatus.Failed,
            IsOnlineTarget = options.TargetWindows?.IsCurrentWindows ?? false,
            BackupRootPath = backupRoot ?? options.BackupRootPath ?? string.Empty,
            TargetWindowsPath = options.TargetWindows?.SystemInfo.WindowsDirectory ?? string.Empty,
            RestorationMethodSummary = methodSummary ?? string.Empty,
            StartedUtc = startedUtc,
            CompletedUtc = DateTimeOffset.UtcNow,
            Elapsed = elapsed,
            SummaryMessage = errorMessage,
            Errors = [errorMessage]
        };

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        var idx = 0;
        while (value >= 1024 && idx < units.Length - 1)
        {
            value /= 1024;
            idx++;
        }

        return idx == 0 ? $"{value:0} {units[idx]}" : $"{value:0.##} {units[idx]}";
    }
}
