using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure.Windows;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Read-only driver scanning engine supporting live Windows, offline Windows installations,
/// and manually selected Windows directories without cross-contaminating host OS metadata.
/// </summary>
public sealed class DriverScanningService : IDriverScanningService
{
    private const int MaxIncludedFilesListed = 500;

    private readonly IInfParser _infParser;
    private readonly IDriverClassifier _classifier;
    private readonly IDriverSignatureInspector _signatureInspector;
    private readonly IOnlineDriverEnumerator _onlineEnumerator;
    private readonly IOfflineRegistryReader _offlineRegistryReader;
    private readonly IPeMetadataReader _peMetadataReader;
    private readonly IInstalledDriverUsageReader? _usageReader;
    private readonly IAppLogger _logger;

    public DriverScanningService(
        IInfParser infParser,
        IDriverClassifier classifier,
        IDriverSignatureInspector signatureInspector,
        IOnlineDriverEnumerator onlineEnumerator,
        IOfflineRegistryReader offlineRegistryReader,
        IPeMetadataReader peMetadataReader,
        IAppLogger logger,
        IInstalledDriverUsageReader? usageReader = null)
    {
        _infParser = infParser ?? throw new ArgumentNullException(nameof(infParser));
        _classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));
        _signatureInspector = signatureInspector ?? throw new ArgumentNullException(nameof(signatureInspector));
        _onlineEnumerator = onlineEnumerator ?? throw new ArgumentNullException(nameof(onlineEnumerator));
        _offlineRegistryReader = offlineRegistryReader ?? throw new ArgumentNullException(nameof(offlineRegistryReader));
        _peMetadataReader = peMetadataReader ?? throw new ArgumentNullException(nameof(peMetadataReader));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _usageReader = usageReader;
    }

    public async Task<DriverScanResult> ScanDriversAsync(
        WindowsInstallation target,
        IProgress<DriverScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();

        if (target is null)
        {
            return new DriverScanResult
            {
                TargetWindowsPath = string.Empty,
                TargetInvalid = true,
                SummaryMessage = "No Windows installation target was provided."
            };
        }

        var windowsDir = target.SystemInfo.WindowsDirectory;
        if (!target.IsUsable ||
            string.IsNullOrWhiteSpace(windowsDir) ||
            windowsDir == "Unavailable" ||
            !Directory.Exists(windowsDir))
        {
            var reason = !string.IsNullOrWhiteSpace(target.ConfidenceReason)
                ? target.ConfidenceReason
                : $"The target Windows directory '{windowsDir}' is invalid or inaccessible.";

            _logger.Warning("Driver scan aborted because target '{WindowsDir}' is invalid: {Reason}", windowsDir, reason);

            return new DriverScanResult
            {
                TargetWindowsPath = windowsDir ?? string.Empty,
                IsOnlineTarget = target.IsCurrentWindows,
                TargetInvalid = true,
                Elapsed = stopwatch.Elapsed,
                SummaryMessage = reason
            };
        }

        var isOnline = target.IsCurrentWindows;
        var issues = new ConcurrentBag<DriverScanIssue>();
        var limitations = new List<string>();
        var packages = new ConcurrentBag<DriverPackageInfo>();

        try
        {
            progress?.Report(new DriverScanProgress
            {
                Percentage = 5,
                Stage = "Correlating Driver Registry",
                Message = isOnline
                    ? "Querying live Windows DriverDatabase and SetupAPI published INFs..."
                    : "Reading offline SYSTEM DriverDatabase strictly read-only..."
            });

            var (folderToPublishedInf, infPathToPublishedInf, oemFilePaths) = await Task.Run(
                () => BuildPublishedInfCorrelation(windowsDir, isOnline, limitations, issues, cancellationToken),
                cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            progress?.Report(new DriverScanProgress
            {
                Percentage = 18,
                Stage = "Enumerating Packages",
                Message = "Discovering driver packages in DriverStore and Windows\\INF..."
            });

            var repoDir = Path.Combine(windowsDir, "System32", "DriverStore", "FileRepository");
            var infDir = Path.Combine(windowsDir, "INF");

            var storeFolders = EnumeratePackageFoldersSafe(repoDir, issues, cancellationToken);

            // Track matched oem*.inf files so any orphaned/unmatched oem*.inf in Windows\INF is still scanned.
            var matchedPublishedInfs = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

            // Offline fallback header map for any oem*.inf not already resolved from the offline SYSTEM hive.
            Dictionary<string, string>? offlineSignatureToOemInf = null;
            if (!isOnline && oemFilePaths.Count > 0)
            {
                var mappedOemNames = new HashSet<string>(folderToPublishedInf.Values, StringComparer.OrdinalIgnoreCase);
                var unmappedOemFiles = oemFilePaths
                    .Where(p => !mappedOemNames.Contains(Path.GetFileName(p)))
                    .ToList();

                if (unmappedOemFiles.Count > 0)
                {
                    offlineSignatureToOemInf = BuildOfflineOemSignatureLookup(unmappedOemFiles, cancellationToken);
                }
            }

            // If DriverStore\FileRepository doesn't exist or is empty, also scan Windows\INF\*.inf directly.
            var fallbackAllInfs = storeFolders.Count == 0
                ? EnumerateInfFilesSafe(infDir, "*.inf", issues, cancellationToken)
                : oemFilePaths;

            var totalWork = storeFolders.Count + fallbackAllInfs.Count;
            if (totalWork == 0)
            {
                stopwatch.Stop();
                return new DriverScanResult
                {
                    TargetWindowsPath = windowsDir,
                    IsOnlineTarget = isOnline,
                    Packages = Array.Empty<DriverPackageInfo>(),
                    Issues = issues.ToArray(),
                    Limitations = limitations,
                    Elapsed = stopwatch.Elapsed,
                    SummaryMessage = $"No driver packages found under '{windowsDir}'."
                };
            }

            var processedCount = 0;
            var parallelOptions = new ParallelOptions
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8)
            };

            // 1. Scan DriverStore\FileRepository packages
            await Parallel.ForEachAsync(storeFolders, parallelOptions, (pkgFolder, ct) =>
            {
                ct.ThrowIfCancellationRequested();

                var scanned = ScanDriverStorePackageFolder(
                    pkgFolder,
                    isOnline,
                    folderToPublishedInf,
                    infPathToPublishedInf,
                    offlineSignatureToOemInf,
                    matchedPublishedInfs,
                    issues,
                    ct);

                foreach (var pkg in scanned)
                {
                    packages.Add(pkg);
                }

                var current = Interlocked.Increment(ref processedCount);
                if (current % 16 == 0 || current == storeFolders.Count)
                {
                    var pct = 20.0 + ((double)current / Math.Max(1, totalWork) * 70.0);
                    progress?.Report(new DriverScanProgress
                    {
                        Percentage = Math.Clamp(pct, 20, 90),
                        Stage = "Scanning DriverStore",
                        CurrentItem = Path.GetFileName(pkgFolder),
                        DiscoveredCount = packages.Count,
                        TotalCount = totalWork,
                        Message = $"Scanned {current}/{storeFolders.Count} DriverStore package(s)..."
                    });
                }

                return ValueTask.CompletedTask;
            }).ConfigureAwait(false);

            // 2. Scan remaining unmatched oem*.inf (or all INF files if DriverStore was absent)
            var unmatchedInfs = fallbackAllInfs
                .Where(p => !matchedPublishedInfs.ContainsKey(Path.GetFileName(p)))
                .ToArray();

            await Parallel.ForEachAsync(unmatchedInfs, parallelOptions, (infPath, ct) =>
            {
                ct.ThrowIfCancellationRequested();

                var pkg = ScanStandaloneInf(infPath, isOnline, issues, ct);
                if (pkg is not null)
                {
                    packages.Add(pkg);
                }

                var current = Interlocked.Increment(ref processedCount);
                if (current % 16 == 0 || current == totalWork)
                {
                    var pct = 20.0 + ((double)current / Math.Max(1, totalWork) * 70.0);
                    progress?.Report(new DriverScanProgress
                    {
                        Percentage = Math.Clamp(pct, 20, 95),
                        Stage = "Scanning Windows INF",
                        CurrentItem = Path.GetFileName(infPath),
                        DiscoveredCount = packages.Count,
                        TotalCount = totalWork,
                        Message = $"Scanned {packages.Count} driver package(s)..."
                    });
                }

                return ValueTask.CompletedTask;
            }).ConfigureAwait(false);

            // 3. Deduplicate & sort deterministically
            var deduplicated = packages
                .GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(p => p.DriverName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.InfName, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            // Online only: mark packages that an installed device is actually bound to (offline stays unknown/null).
            if (isOnline && _usageReader is not null)
            {
                try
                {
                    deduplicated = DriverUsageAnnotator.Annotate(
                        deduplicated,
                        _usageReader.ReadInfNamesInUse(cancellationToken));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.Warning("Driver usage detection failed: {Message}", ex.Message);
                }
            }

            stopwatch.Stop();

            progress?.Report(new DriverScanProgress
            {
                Percentage = 100,
                Stage = "Scan Complete",
                DiscoveredCount = deduplicated.Length,
                TotalCount = deduplicated.Length,
                Message = $"Completed scan of {deduplicated.Length} driver package(s) in {stopwatch.Elapsed:mm\\:ss}."
            });

            _logger.Information(
                "Driver scan completed for {WindowsDir} ({Mode}): {Count} package(s), {IssueCount} issue(s), elapsed {Elapsed}.",
                windowsDir,
                isOnline ? "Online" : "Offline",
                deduplicated.Length,
                issues.Count,
                stopwatch.Elapsed);

            return new DriverScanResult
            {
                TargetWindowsPath = windowsDir,
                IsOnlineTarget = isOnline,
                Packages = deduplicated,
                Issues = issues.ToArray(),
                Limitations = limitations,
                Elapsed = stopwatch.Elapsed,
                WasCancelled = false,
                SummaryMessage = $"Discovered {deduplicated.Length} driver package(s) in {stopwatch.Elapsed:mm\\:ss}."
            };
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            _logger.Information("Driver scan cancelled for {WindowsDir} after {Elapsed}.", windowsDir, stopwatch.Elapsed);

            return new DriverScanResult
            {
                TargetWindowsPath = windowsDir,
                IsOnlineTarget = isOnline,
                Packages = packages.ToArray(),
                Issues = issues.ToArray(),
                Limitations = limitations,
                Elapsed = stopwatch.Elapsed,
                WasCancelled = true,
                SummaryMessage = "Driver scan was cancelled."
            };
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.Error(ex, "Driver scan failed unexpectedly for {WindowsDir}.", windowsDir);
            issues.Add(new DriverScanIssue
            {
                SourcePath = windowsDir,
                Message = ex.Message,
                IsError = true
            });

            return new DriverScanResult
            {
                TargetWindowsPath = windowsDir,
                IsOnlineTarget = isOnline,
                Packages = packages.ToArray(),
                Issues = issues.ToArray(),
                Limitations = limitations,
                Elapsed = stopwatch.Elapsed,
                SummaryMessage = $"Driver scan failed: {ex.Message}"
            };
        }
    }

    private (
        Dictionary<string, string> FolderToPublishedInf,
        Dictionary<string, string> InfPathToPublishedInf,
        List<string> OemInfFiles)
        BuildPublishedInfCorrelation(
            string windowsDir,
            bool isOnline,
            List<string> limitations,
            ConcurrentBag<DriverScanIssue> issues,
            CancellationToken cancellationToken)
    {
        var folderToPublished = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var infPathToPublished = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var infDir = Path.Combine(windowsDir, "INF");
        var oemFiles = EnumerateInfFilesSafe(infDir, "oem*.inf", issues, cancellationToken);

        if (isOnline)
        {
            var onlineMappings = _onlineEnumerator.GetPublishedInfToDriverStorePaths(windowsDir, cancellationToken);
            foreach (var kvp in onlineMappings)
            {
                var publishedName = kvp.Key;
                var targetPath = kvp.Value;
                if (targetPath.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
                {
                    infPathToPublished[NormalizePath(targetPath)] = publishedName;
                    var parentFolder = Path.GetFileName(Path.GetDirectoryName(targetPath));
                    if (!string.IsNullOrWhiteSpace(parentFolder))
                    {
                        folderToPublished[parentFolder] = publishedName;
                    }
                }
                else
                {
                    var folderName = Path.GetFileName(targetPath.TrimEnd('\\'));
                    if (!string.IsNullOrWhiteSpace(folderName))
                    {
                        folderToPublished[folderName] = publishedName;
                    }
                }
            }
        }
        else
        {
            limitations.Add("Offline signature trust verification uses the package's own .cat/.sys signer rather than host OS CatRoot trust.");
            limitations.Add("Live PnP device attachment state cannot be queried for an offline Windows installation.");

            var systemHivePath = Path.Combine(windowsDir, "System32", "Config", "SYSTEM");
            var offlineDb = _offlineRegistryReader.ReadSystemDriverInfMappings(systemHivePath, cancellationToken);
            if (offlineDb.HiveParsed)
            {
                foreach (var kvp in offlineDb.PublishedInfToPackageFolder)
                {
                    var infName = kvp.Key;
                    var pkgFolder = kvp.Value;
                    if (!string.IsNullOrWhiteSpace(pkgFolder))
                    {
                        folderToPublished[pkgFolder] = infName;
                    }
                }
            }
            else
            {
                limitations.Add($"Offline SYSTEM DriverDatabase could not be parsed ({offlineDb.ErrorMessage}); published oem*.inf correlation uses INF header matching.");
            }
        }

        return (folderToPublished, infPathToPublished, oemFiles);
    }

    private Dictionary<string, string> BuildOfflineOemSignatureLookup(
        List<string> oemFilePaths,
        CancellationToken cancellationToken)
    {
        var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var oemPath in oemFilePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parsed = _infParser.Parse(oemPath, cancellationToken);
            if (!parsed.ParsedSuccessfully)
            {
                continue;
            }

            var sig = BuildCorrelationSignature(parsed);
            if (!string.IsNullOrWhiteSpace(sig))
            {
                lookup.TryAdd(sig, Path.GetFileName(oemPath));
            }
        }

        return lookup;
    }

    private IReadOnlyList<DriverPackageInfo> ScanDriverStorePackageFolder(
        string pkgFolder,
        bool isOnline,
        IReadOnlyDictionary<string, string> folderToPublishedInf,
        IReadOnlyDictionary<string, string> infPathToPublishedInf,
        IReadOnlyDictionary<string, string>? offlineSignatureToOemInf,
        ConcurrentDictionary<string, byte> matchedPublishedInfs,
        ConcurrentBag<DriverScanIssue> issues,
        CancellationToken cancellationToken)
    {
        var folderName = Path.GetFileName(pkgFolder);
        List<string> allFiles;
        long totalSizeBytes = 0;

        try
        {
            allFiles = Directory.EnumerateFiles(pkgFolder, "*", SearchOption.AllDirectories).ToList();
            foreach (var file in allFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    totalSizeBytes += new FileInfo(file).Length;
                }
                catch
                {
                    // Skip individual stat error while continuing package inspection.
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            issues.Add(new DriverScanIssue
            {
                SourcePath = pkgFolder,
                Message = $"Inaccessible DriverStore package folder: {ex.Message}",
                IsError = true
            });

            return
            [
                new DriverPackageInfo
                {
                    Id = NormalizePath(pkgFolder).ToLowerInvariant(),
                    DriverName = folderName,
                    InfName = folderName,
                    PackageSource = "DriverStore",
                    PackageLocation = pkgFolder,
                    Status = DriverPackageStatus.FailedAnalysis,
                    StatusReason = ex.Message
                }
            ];
        }

        var infFiles = allFiles
            .Where(f => f.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Path.GetDirectoryName(f)?.Length ?? int.MaxValue)
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (infFiles.Count == 0)
        {
            return
            [
                new DriverPackageInfo
                {
                    Id = NormalizePath(pkgFolder).ToLowerInvariant(),
                    DriverName = folderName,
                    InfName = "Unavailable",
                    PackageSource = "DriverStore",
                    PackageLocation = pkgFolder,
                    SizeBytes = totalSizeBytes,
                    IncludedFiles = BuildRelativeFileList(pkgFolder, allFiles),
                    Status = DriverPackageStatus.FailedAnalysis,
                    StatusReason = "Package folder contains no .inf setup file."
                }
            ];
        }

        var relativeFiles = BuildRelativeFileList(pkgFolder, allFiles);
        var results = new List<DriverPackageInfo>(infFiles.Count);

        foreach (var infPath in infFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var parsed = _infParser.Parse(infPath, cancellationToken);
            var normalizedInfPath = NormalizePath(infPath);

            var publishedInf = string.Empty;
            if (infPathToPublishedInf.TryGetValue(normalizedInfPath, out var byPath))
            {
                publishedInf = byPath;
            }
            else if (folderToPublishedInf.TryGetValue(folderName, out var byFolder))
            {
                publishedInf = byFolder;
            }
            else if (offlineSignatureToOemInf is not null && parsed.ParsedSuccessfully)
            {
                var sig = BuildCorrelationSignature(parsed);
                if (!string.IsNullOrWhiteSpace(sig) && offlineSignatureToOemInf.TryGetValue(sig, out var bySig))
                {
                    publishedInf = bySig;
                }
            }

            if (!string.IsNullOrWhiteSpace(publishedInf))
            {
                matchedPublishedInfs.TryAdd(publishedInf, 0);
            }

            if (!parsed.ParsedSuccessfully)
            {
                issues.Add(new DriverScanIssue
                {
                    SourcePath = infPath,
                    Message = parsed.ErrorMessage,
                    IsError = true
                });

                results.Add(new DriverPackageInfo
                {
                    Id = normalizedInfPath.ToLowerInvariant(),
                    DriverName = Path.GetFileNameWithoutExtension(infPath),
                    InfName = !string.IsNullOrWhiteSpace(publishedInf) ? publishedInf : Path.GetFileName(infPath),
                    OriginalInfName = Path.GetFileName(infPath),
                    PublishedInfName = publishedInf,
                    InfPath = infPath,
                    PackageSource = "DriverStore",
                    PackageLocation = pkgFolder,
                    SizeBytes = totalSizeBytes,
                    IncludedFiles = relativeFiles,
                    Status = DriverPackageStatus.FailedAnalysis,
                    StatusReason = parsed.ErrorMessage
                });
                continue;
            }

            var architecture = ResolvePackageArchitecture(parsed.ArchitectureHint, folderName, allFiles);
            var driverName = FirstNonEmpty(
                parsed.DriverName,
                !string.IsNullOrWhiteSpace(parsed.DriverClass)
                    ? $"{parsed.DriverClass} ({parsed.InfFileName})"
                    : string.Empty,
                parsed.InfFileName);

            var signature = _signatureInspector.InspectSignature(
                pkgFolder,
                parsed.CatalogFile,
                relativeFiles,
                isOnline);

            var category = _classifier.Classify(
                parsed.DriverClass,
                parsed.ClassGuid,
                driverName,
                parsed.ProviderName,
                parsed.HardwareIds);

            var isInbox = string.IsNullOrWhiteSpace(publishedInf) &&
                          parsed.ProviderName.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);

            results.Add(new DriverPackageInfo
            {
                Id = normalizedInfPath.ToLowerInvariant(),
                DriverName = driverName,
                InfName = !string.IsNullOrWhiteSpace(publishedInf) ? publishedInf : parsed.InfFileName,
                OriginalInfName = parsed.InfFileName,
                PublishedInfName = publishedInf,
                ProviderName = FirstNonEmpty(parsed.ProviderName, "Unavailable"),
                ManufacturerName = FirstNonEmpty(parsed.ManufacturerName, parsed.ProviderName, "Unavailable"),
                Version = FirstNonEmpty(parsed.Version, "Unavailable"),
                Date = FirstNonEmpty(parsed.Date, "Unavailable"),
                Category = category,
                DriverClass = FirstNonEmpty(parsed.DriverClass, category.ToString()),
                ClassGuid = parsed.ClassGuid,
                Architecture = architecture,
                InfPath = infPath,
                PackageSource = "DriverStore",
                PackageLocation = pkgFolder,
                CatalogFile = parsed.CatalogFile,
                DigitalSignature = signature,
                SizeBytes = totalSizeBytes,
                IsInbox = isInbox,
                HardwareIds = parsed.HardwareIds,
                DeviceDescriptions = parsed.DeviceDescriptions,
                IncludedFiles = relativeFiles,
                Status = DriverPackageStatus.Extractable,
                StatusReason = "Package verified in DriverStore."
            });
        }

        return results;
    }

    private DriverPackageInfo? ScanStandaloneInf(
        string infPath,
        bool isOnline,
        ConcurrentBag<DriverScanIssue> issues,
        CancellationToken cancellationToken)
    {
        var parsed = _infParser.Parse(infPath, cancellationToken);
        var normalizedPath = NormalizePath(infPath);
        var fileName = Path.GetFileName(infPath);

        long sizeBytes = 0;
        try
        {
            sizeBytes = new FileInfo(infPath).Length;
        }
        catch
        {
            // Ignore stat failure.
        }

        if (!parsed.ParsedSuccessfully)
        {
            issues.Add(new DriverScanIssue
            {
                SourcePath = infPath,
                Message = parsed.ErrorMessage,
                IsError = true
            });

            return new DriverPackageInfo
            {
                Id = normalizedPath.ToLowerInvariant(),
                DriverName = Path.GetFileNameWithoutExtension(infPath),
                InfName = fileName,
                OriginalInfName = fileName,
                PublishedInfName = fileName.StartsWith("oem", StringComparison.OrdinalIgnoreCase) ? fileName : string.Empty,
                InfPath = infPath,
                PackageSource = "Windows INF",
                PackageLocation = Path.GetDirectoryName(infPath) ?? string.Empty,
                SizeBytes = sizeBytes,
                IncludedFiles = [fileName],
                Status = DriverPackageStatus.FailedAnalysis,
                StatusReason = parsed.ErrorMessage
            };
        }

        var driverName = FirstNonEmpty(
            parsed.DriverName,
            !string.IsNullOrWhiteSpace(parsed.DriverClass)
                ? $"{parsed.DriverClass} ({fileName})"
                : string.Empty,
            fileName);

        var category = _classifier.Classify(
            parsed.DriverClass,
            parsed.ClassGuid,
            driverName,
            parsed.ProviderName,
            parsed.HardwareIds);

        var architecture = FirstNonEmpty(parsed.ArchitectureHint, "Unavailable");
        var infDir = Path.GetDirectoryName(infPath) ?? string.Empty;
        var signature = !string.IsNullOrWhiteSpace(parsed.CatalogFile)
            ? _signatureInspector.InspectSignature(infDir, parsed.CatalogFile, Array.Empty<string>(), isOnline)
            : "Unavailable (INF only — no DriverStore package folder)";

        return new DriverPackageInfo
        {
            Id = normalizedPath.ToLowerInvariant(),
            DriverName = driverName,
            InfName = fileName,
            OriginalInfName = fileName,
            PublishedInfName = fileName.StartsWith("oem", StringComparison.OrdinalIgnoreCase) ? fileName : string.Empty,
            ProviderName = FirstNonEmpty(parsed.ProviderName, "Unavailable"),
            ManufacturerName = FirstNonEmpty(parsed.ManufacturerName, parsed.ProviderName, "Unavailable"),
            Version = FirstNonEmpty(parsed.Version, "Unavailable"),
            Date = FirstNonEmpty(parsed.Date, "Unavailable"),
            Category = category,
            DriverClass = FirstNonEmpty(parsed.DriverClass, category.ToString()),
            ClassGuid = parsed.ClassGuid,
            Architecture = architecture,
            InfPath = infPath,
            PackageSource = "Windows INF",
            PackageLocation = infDir,
            CatalogFile = parsed.CatalogFile,
            DigitalSignature = signature,
            SizeBytes = sizeBytes,
            IsInbox = !fileName.StartsWith("oem", StringComparison.OrdinalIgnoreCase),
            HardwareIds = parsed.HardwareIds,
            DeviceDescriptions = parsed.DeviceDescriptions,
            IncludedFiles = [fileName, .. parsed.ReferencedFiles.Take(MaxIncludedFilesListed - 1)],
            Status = DriverPackageStatus.Analyzed,
            StatusReason = "Analyzed from Windows\\INF (DriverStore folder not correlated)."
        };
    }

    private string ResolvePackageArchitecture(
        string infArchHint,
        string folderName,
        IReadOnlyList<string> allFiles)
    {
        if (!string.IsNullOrWhiteSpace(infArchHint))
        {
            return infArchHint;
        }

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

        if (folderName.Contains("_wow64_", StringComparison.OrdinalIgnoreCase))
        {
            return "x64 / x86";
        }

        var peBinary = allFiles.FirstOrDefault(f =>
            f.EndsWith(".sys", StringComparison.OrdinalIgnoreCase) ||
            f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(peBinary))
        {
            var peMeta = _peMetadataReader.ReadMetadata(peBinary);
            if (!string.IsNullOrWhiteSpace(peMeta.Architecture) && peMeta.Architecture != "Unavailable")
            {
                return peMeta.Architecture;
            }
        }

        return "Unavailable";
    }

    private static List<string> EnumeratePackageFoldersSafe(
        string repoDir,
        ConcurrentBag<DriverScanIssue> issues,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(repoDir))
        {
            issues.Add(new DriverScanIssue
            {
                SourcePath = repoDir,
                Message = "DriverStore\\FileRepository directory was not found.",
                IsError = false
            });
            return [];
        }

        try
        {
            var list = new List<string>();
            foreach (var dir in Directory.EnumerateDirectories(repoDir))
            {
                cancellationToken.ThrowIfCancellationRequested();
                list.Add(dir);
            }

            return list;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            issues.Add(new DriverScanIssue
            {
                SourcePath = repoDir,
                Message = $"Unable to enumerate DriverStore\\FileRepository: {ex.Message}",
                IsError = true
            });
            return [];
        }
    }

    private static List<string> EnumerateInfFilesSafe(
        string infDir,
        string searchPattern,
        ConcurrentBag<DriverScanIssue> issues,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(infDir))
        {
            return [];
        }

        try
        {
            var list = new List<string>();
            foreach (var file in Directory.EnumerateFiles(infDir, searchPattern, SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                list.Add(file);
            }

            return list;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            issues.Add(new DriverScanIssue
            {
                SourcePath = infDir,
                Message = $"Unable to enumerate INF files in '{infDir}': {ex.Message}",
                IsError = true
            });
            return [];
        }
    }

    private static IReadOnlyList<string> BuildRelativeFileList(string pkgFolder, List<string> allFiles)
    {
        return allFiles
            .Take(MaxIncludedFilesListed)
            .Select(f => Path.GetRelativePath(pkgFolder, f))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string BuildCorrelationSignature(ParsedInfMetadata parsed)
    {
        if (string.IsNullOrWhiteSpace(parsed.CatalogFile) && string.IsNullOrWhiteSpace(parsed.Version))
        {
            return string.Empty;
        }

        return $"{parsed.CatalogFile}|{parsed.Version}|{parsed.Date}|{parsed.ClassGuid}".ToLowerInvariant();
    }

    private static string NormalizePath(string path) =>
        string.IsNullOrWhiteSpace(path) ? string.Empty : path.Trim().TrimEnd('\\');

    private static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;
}
