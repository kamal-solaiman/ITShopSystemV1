using System.IO;
using System.Security;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Read-only Windows detection service for current OS, offline volumes, and manual folder selection.
/// Never loads offline registry hives into the live registry, never executes offline binaries,
/// and never modifies partitions or files.
/// </summary>
public sealed class WindowsDetectionService : IWindowsDetectionService
{
    private readonly IStorageDiscoveryService _storageDiscoveryService;
    private readonly ICurrentWindowsRegistryReader _currentRegistryReader;
    private readonly IOfflineRegistryReader _offlineRegistryReader;
    private readonly IPeMetadataReader _peMetadataReader;
    private readonly IAppLogger _logger;

    public WindowsDetectionService(
        IStorageDiscoveryService storageDiscoveryService,
        ICurrentWindowsRegistryReader currentRegistryReader,
        IOfflineRegistryReader offlineRegistryReader,
        IPeMetadataReader peMetadataReader,
        IAppLogger logger)
    {
        _storageDiscoveryService = storageDiscoveryService ?? throw new ArgumentNullException(nameof(storageDiscoveryService));
        _currentRegistryReader = currentRegistryReader ?? throw new ArgumentNullException(nameof(currentRegistryReader));
        _offlineRegistryReader = offlineRegistryReader ?? throw new ArgumentNullException(nameof(offlineRegistryReader));
        _peMetadataReader = peMetadataReader ?? throw new ArgumentNullException(nameof(peMetadataReader));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<WindowsInstallation?> DetectCurrentWindowsAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() => DetectCurrentInternal(partitions: null, cancellationToken), cancellationToken);
    }

    public async Task<WindowsDetectionResult> DetectAllAsync(
        IProgress<WindowsDetectionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        var errors = new List<string>();

        try
        {
            var storageProgress = progress is null
                ? null
                : new Progress<WindowsDetectionProgress>(p =>
                    progress.Report(p with { Percentage = Math.Clamp(p.Percentage * 0.4, 0, 40) }));

            var storage = await _storageDiscoveryService
                .DiscoverStorageAsync(storageProgress, cancellationToken)
                .ConfigureAwait(false);

            warnings.AddRange(storage.Warnings);
            errors.AddRange(storage.Errors);

            if (storage.WasCancelled || cancellationToken.IsCancellationRequested)
            {
                return new WindowsDetectionResult
                {
                    Storage = storage,
                    Warnings = warnings,
                    Errors = errors,
                    WasCancelled = true
                };
            }

            progress?.Report(new WindowsDetectionProgress
            {
                Percentage = 45,
                Stage = "Current OS Detection",
                Message = "Inspecting running Windows installation..."
            });

            var current = await Task.Run(
                () => DetectCurrentInternal(storage.Partitions, cancellationToken),
                cancellationToken).ConfigureAwait(false);

            var offlineProgress = progress is null
                ? null
                : new Progress<WindowsDetectionProgress>(p =>
                    progress.Report(p with { Percentage = 50 + Math.Clamp(p.Percentage * 0.5, 0, 50) }));

            var offlineCandidates = await DetectOfflineWindowsAsync(
                storage.Partitions,
                offlineProgress,
                cancellationToken).ConfigureAwait(false);

            var currentWinDir = NormalizePath(current?.SystemInfo.WindowsDirectory);
            var filteredOffline = offlineCandidates
                .Where(o => string.IsNullOrWhiteSpace(currentWinDir) ||
                            !string.Equals(NormalizePath(o.SystemInfo.WindowsDirectory), currentWinDir, StringComparison.OrdinalIgnoreCase))
                .ToArray();

            progress?.Report(new WindowsDetectionProgress
            {
                Percentage = 100,
                Stage = "Detection Complete",
                Message = $"Detected {(current is not null ? 1 : 0)} live OS and {filteredOffline.Length} offline candidate(s)."
            });

            return new WindowsDetectionResult
            {
                CurrentInstallation = current,
                OfflineInstallations = filteredOffline,
                Storage = storage,
                Warnings = warnings,
                Errors = errors,
                WasCancelled = false
            };
        }
        catch (OperationCanceledException)
        {
            _logger.Information("Windows detection was cancelled.");
            return new WindowsDetectionResult
            {
                Warnings = warnings,
                Errors = errors,
                WasCancelled = true
            };
        }
        catch (Exception ex)
        {
            var msg = $"Windows detection failed: {ex.Message}";
            _logger.Error(ex, "Windows detection failed: {Message}", ex.Message);
            errors.Add(msg);
            return new WindowsDetectionResult
            {
                Warnings = warnings,
                Errors = errors
            };
        }
    }

    public Task<IReadOnlyList<WindowsInstallation>> DetectOfflineWindowsAsync(
        IEnumerable<StoragePartition> partitions,
        IProgress<WindowsDetectionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(partitions);
        return Task.Run(() => DetectOfflineInternal(partitions.ToArray(), progress, cancellationToken), cancellationToken);
    }

    public Task<WindowsInstallation> ValidateManualWindowsFolderAsync(
        string folderPath,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => ValidateManualInternal(folderPath, cancellationToken), cancellationToken);
    }

    private WindowsInstallation? DetectCurrentInternal(
        IReadOnlyList<StoragePartition>? partitions,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var snapshot = _currentRegistryReader.ReadCurrentWindows();
        if (!snapshot.IsSupportedPlatform || string.IsNullOrWhiteSpace(snapshot.WindowsDirectory))
        {
            return null;
        }

        var windowsDir = snapshot.WindowsDirectory;
        var systemDir = !string.IsNullOrWhiteSpace(snapshot.SystemDirectory)
            ? snapshot.SystemDirectory
            : Path.Combine(windowsDir, "System32");

        var configDir = Path.Combine(systemDir, "Config");
        var systemHive = Path.Combine(configDir, "SYSTEM");
        var softwareHive = Path.Combine(configDir, "SOFTWARE");
        var driverStore = Path.Combine(systemDir, "DriverStore");
        var infDir = Path.Combine(windowsDir, "INF");
        var kernelPath = Path.Combine(systemDir, "ntoskrnl.exe");

        var buildNum = FormatBuildWithUbr(snapshot.CurrentBuildNumber, snapshot.UpdateBuildRevision);
        var productName = NormalizeProductName(snapshot.ProductName, snapshot.CurrentBuildNumber);
        var displayVersion = FirstNonEmpty(snapshot.DisplayVersion, snapshot.ReleaseId, "Unavailable");
        var versionText = FormatVersionString(snapshot.MajorVersion, snapshot.MinorVersion, buildNum, snapshot.CurrentVersion);

        var matchedPartition = FindMatchingPartition(partitions, snapshot.SystemDrive, windowsDir);
        var partitionDisplay = matchedPartition?.DisplayName
            ?? (!string.IsNullOrWhiteSpace(snapshot.SystemDrive)
                ? $"System Drive ({snapshot.SystemDrive})"
                : "Live System Volume");

        return new WindowsInstallation
        {
            Id = $"current-{windowsDir.ToLowerInvariant()}",
            IsCurrentWindows = true,
            IsManualSelection = false,
            Confidence = WindowsDetectionConfidence.ValidInstallation,
            ConfidenceReason = snapshot.IsWinPE
                ? "Verified running Windows Preinstallation Environment (WinPE)."
                : "Verified running Windows installation via live registry and system APIs.",
            DiskNumber = matchedPartition?.DiskNumber,
            PartitionNumber = matchedPartition?.PartitionNumber,
            PartitionId = matchedPartition?.Id ?? string.Empty,
            PartitionDisplay = partitionDisplay,
            VolumeGuidPath = matchedPartition?.VolumeGuidPath ?? string.Empty,
            HasSystem32Directory = SafeDirectoryExists(systemDir),
            HasConfigDirectory = SafeDirectoryExists(configDir),
            HasSystemHive = SafeFileExists(systemHive),
            HasSoftwareHive = SafeFileExists(softwareHive),
            HasDriverStore = SafeDirectoryExists(driverStore),
            HasInfDirectory = SafeDirectoryExists(infDir),
            HasKernelBinary = SafeFileExists(kernelPath),
            SystemInfo = new WindowsSystemInformation
            {
                Edition = FirstNonEmpty(snapshot.EditionId, "Unavailable"),
                ProductName = FirstNonEmpty(productName, "Windows"),
                DisplayVersion = displayVersion,
                Version = versionText,
                BuildNumber = FirstNonEmpty(buildNum, "Unavailable"),
                Architecture = FirstNonEmpty(snapshot.Architecture, "Unavailable"),
                SystemDrive = FirstNonEmpty(snapshot.SystemDrive, "Unavailable"),
                WindowsDirectory = windowsDir,
                SystemDirectory = systemDir,
                InstallationPath = windowsDir,
                InstallationType = snapshot.InstallationType,
                IsWinPE = snapshot.IsWinPE
            }
        };
    }

    private IReadOnlyList<WindowsInstallation> DetectOfflineInternal(
        IReadOnlyList<StoragePartition> partitions,
        IProgress<WindowsDetectionProgress>? progress,
        CancellationToken cancellationToken)
    {
        var results = new List<WindowsInstallation>();
        if (partitions.Count == 0)
        {
            progress?.Report(new WindowsDetectionProgress
            {
                Percentage = 100,
                Stage = "Offline Windows Scan",
                Message = "No storage partitions available to inspect."
            });
            return results;
        }

        var currentLiveWinDir = NormalizePath(
            _currentRegistryReader.ReadCurrentWindows().WindowsDirectory);

        for (var i = 0; i < partitions.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var partition = partitions[i];
            var pct = ((double)(i + 1) / partitions.Count) * 100.0;

            progress?.Report(new WindowsDetectionProgress
            {
                Percentage = pct,
                Stage = "Offline Windows Scan",
                CurrentPath = partition.RootPath,
                Message = $"Inspecting {partition.DisplayName}..."
            });

            if (!partition.HasAccessibleFileSystemPath)
            {
                _logger.Information("Skipping inaccessible partition {Partition}: {Reason}", partition.DisplayName, partition.AccessibilityNote);
                continue;
            }

            try
            {
                var candidateWinDir = Path.Combine(partition.RootPath, "Windows");
                if (!SafeDirectoryExists(candidateWinDir))
                {
                    if (LooksLikeSetupOrRecoveryMedia(partition.RootPath))
                    {
                        _logger.Information("Partition {RootPath} contains setup/recovery media without an installed Windows directory; skipping.", partition.RootPath);
                    }

                    continue;
                }

                if (!string.IsNullOrWhiteSpace(currentLiveWinDir) &&
                    string.Equals(NormalizePath(candidateWinDir), currentLiveWinDir, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var installation = InspectWindowsDirectory(
                    windowsDir: candidateWinDir,
                    partition: partition,
                    isManualSelection: false,
                    cancellationToken: cancellationToken);

                results.Add(installation);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
            {
                _logger.Warning("Access denied inspecting partition {RootPath}: {Message}", partition.RootPath, ex.Message);
                results.Add(CreateAccessDeniedInstallation(partition, Path.Combine(partition.RootPath, "Windows"), isManual: false, ex.Message));
            }
            catch (Exception ex)
            {
                _logger.Warning("Error inspecting partition {RootPath}: {Message}", partition.RootPath, ex.Message);
            }
        }

        return results;
    }

    private WindowsInstallation ValidateManualInternal(string folderPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return CreateInvalidManualInstallation(
                string.Empty,
                WindowsDetectionConfidence.NotAWindowsInstallation,
                "No folder path was provided.");
        }

        var trimmed = folderPath.Trim();
        if (!SafeDirectoryExists(trimmed))
        {
            return CreateInvalidManualInstallation(
                trimmed,
                WindowsDetectionConfidence.Unavailable,
                $"The selected folder '{trimmed}' does not exist or is not accessible.");
        }

        var targetWindowsDir = trimmed;
        if (!SafeDirectoryExists(Path.Combine(trimmed, "System32")))
        {
            var nestedWindows = Path.Combine(trimmed, "Windows");
            if (SafeDirectoryExists(nestedWindows))
            {
                targetWindowsDir = nestedWindows;
            }
        }

        try
        {
            var currentSnapshot = _currentRegistryReader.ReadCurrentWindows();
            var isCurrent = !string.IsNullOrWhiteSpace(currentSnapshot.WindowsDirectory) &&
                            string.Equals(
                                NormalizePath(targetWindowsDir),
                                NormalizePath(currentSnapshot.WindowsDirectory),
                                StringComparison.OrdinalIgnoreCase);

            var inspected = InspectWindowsDirectory(
                windowsDir: targetWindowsDir,
                partition: null,
                isManualSelection: true,
                cancellationToken: cancellationToken);

            if (isCurrent)
            {
                return inspected with
                {
                    IsCurrentWindows = true,
                    ConfidenceReason = $"{inspected.ConfidenceReason} (Matches currently running Windows directory.)"
                };
            }

            return inspected;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            return CreateAccessDeniedInstallation(null, targetWindowsDir, isManual: true, ex.Message);
        }
        catch (Exception ex)
        {
            return CreateInvalidManualInstallation(
                targetWindowsDir,
                WindowsDetectionConfidence.NotAWindowsInstallation,
                $"Could not validate '{targetWindowsDir}': {ex.Message}");
        }
    }

    private WindowsInstallation InspectWindowsDirectory(
        string windowsDir,
        StoragePartition? partition,
        bool isManualSelection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var systemDir = Path.Combine(windowsDir, "System32");
        var configDir = Path.Combine(systemDir, "Config");
        var systemHive = Path.Combine(configDir, "SYSTEM");
        var softwareHive = Path.Combine(configDir, "SOFTWARE");
        var driverStore = Path.Combine(systemDir, "DriverStore");
        var infDir = Path.Combine(windowsDir, "INF");
        var kernelPath = Path.Combine(systemDir, "ntoskrnl.exe");

        var hasSystem32 = SafeDirectoryExists(systemDir);
        var hasConfig = SafeDirectoryExists(configDir);
        var hasSystemHive = SafeFileExists(systemHive);
        var hasSoftwareHive = SafeFileExists(softwareHive);
        var hasDriverStore = SafeDirectoryExists(driverStore);
        var hasInf = SafeDirectoryExists(infDir);
        var hasKernel = SafeFileExists(kernelPath);

        var rootPath = partition?.RootPath ?? Path.GetPathRoot(windowsDir) ?? string.Empty;
        var hasSetupMediaMarkers = !string.IsNullOrWhiteSpace(rootPath) && LooksLikeSetupMedia(rootPath);

        var offlineMeta = hasSoftwareHive
            ? _offlineRegistryReader.ReadSoftwareCurrentVersion(softwareHive, cancellationToken)
            : new OfflineWindowsRegistryMetadata { HiveParsed = false };

        var peMeta = hasKernel
            ? _peMetadataReader.ReadMetadata(kernelPath)
            : new PeBinaryMetadata();

        var isWinPeImage = string.Equals(offlineMeta.InstallationType, "WindowsPE", StringComparison.OrdinalIgnoreCase);

        var (confidence, reason) = ClassifyInstallation(
            windowsDir,
            hasSystem32,
            hasConfig,
            hasSystemHive,
            hasSoftwareHive,
            hasDriverStore,
            hasInf,
            hasKernel,
            hasSetupMediaMarkers,
            isWinPeImage,
            offlineMeta);

        var rawBuild = FirstNonEmpty(
            offlineMeta.CurrentBuildNumber,
            ExtractBuildFromVersion(peMeta.FileVersion));

        var formattedBuild = FormatBuildWithUbr(rawBuild, offlineMeta.UpdateBuildRevision);
        var productName = NormalizeProductName(offlineMeta.ProductName, rawBuild);
        var version = FormatVersionString(
            offlineMeta.MajorVersion,
            offlineMeta.MinorVersion,
            formattedBuild,
            FirstNonEmpty(offlineMeta.CurrentVersion, peMeta.ProductVersion, peMeta.FileVersion));

        var systemDrive = !string.IsNullOrWhiteSpace(partition?.DriveLetter)
            ? partition.DriveLetter
            : (Path.GetPathRoot(windowsDir)?.TrimEnd('\\') ?? "Unavailable");

        var partitionDisplay = partition?.DisplayName
            ?? (!string.IsNullOrWhiteSpace(systemDrive) && systemDrive != "Unavailable"
                ? $"Drive ({systemDrive})"
                : "Manual Folder Selection");

        return new WindowsInstallation
        {
            Id = $"{(isManualSelection ? "manual" : "offline")}-{windowsDir.ToLowerInvariant()}",
            IsCurrentWindows = false,
            IsManualSelection = isManualSelection,
            Confidence = confidence,
            ConfidenceReason = reason,
            DiskNumber = partition?.DiskNumber,
            PartitionNumber = partition?.PartitionNumber,
            PartitionId = partition?.Id ?? string.Empty,
            PartitionDisplay = partitionDisplay,
            VolumeGuidPath = partition?.VolumeGuidPath ?? string.Empty,
            HasSystem32Directory = hasSystem32,
            HasConfigDirectory = hasConfig,
            HasSystemHive = hasSystemHive,
            HasSoftwareHive = hasSoftwareHive,
            HasDriverStore = hasDriverStore,
            HasInfDirectory = hasInf,
            HasKernelBinary = hasKernel,
            SystemInfo = new WindowsSystemInformation
            {
                Edition = FirstNonEmpty(offlineMeta.EditionId, "Unavailable"),
                ProductName = FirstNonEmpty(productName, isWinPeImage ? "Windows PE / Recovery" : "Unavailable"),
                DisplayVersion = FirstNonEmpty(offlineMeta.DisplayVersion, offlineMeta.ReleaseId, "Unavailable"),
                Version = version,
                BuildNumber = FirstNonEmpty(formattedBuild, "Unavailable"),
                Architecture = FirstNonEmpty(peMeta.Architecture, "Unavailable"),
                SystemDrive = FirstNonEmpty(systemDrive, "Unavailable"),
                WindowsDirectory = windowsDir,
                SystemDirectory = hasSystem32 ? systemDir : "Unavailable",
                InstallationPath = windowsDir,
                InstallationType = offlineMeta.InstallationType,
                IsWinPE = isWinPeImage
            }
        };
    }

    private static (WindowsDetectionConfidence Confidence, string Reason) ClassifyInstallation(
        string windowsDir,
        bool hasSystem32,
        bool hasConfig,
        bool hasSystemHive,
        bool hasSoftwareHive,
        bool hasDriverStore,
        bool hasInf,
        bool hasKernel,
        bool hasSetupMediaMarkers,
        bool isWinPeImage,
        OfflineWindowsRegistryMetadata offlineMeta)
    {
        if (!hasSystem32 && !hasConfig && !hasInf)
        {
            return (
                WindowsDetectionConfidence.NotAWindowsInstallation,
                $"'{windowsDir}' does not contain System32, System32\\Config, or INF directories.");
        }

        if (hasSetupMediaMarkers && (!hasSoftwareHive || !hasSystemHive))
        {
            return (
                WindowsDetectionConfidence.NotAWindowsInstallation,
                "Folder appears to be Windows installation/setup media rather than an installed Windows OS.");
        }

        if (!hasSystem32 || !hasConfig || (!hasSoftwareHive && !hasSystemHive))
        {
            var missing = new List<string>();
            if (!hasSystem32) missing.Add("System32");
            if (!hasConfig) missing.Add("System32\\Config");
            if (!hasSoftwareHive) missing.Add("Config\\SOFTWARE");
            if (!hasSystemHive) missing.Add("Config\\SYSTEM");

            return (
                WindowsDetectionConfidence.IncompleteInstallation,
                $"Incomplete Windows structure in '{windowsDir}': missing {string.Join(", ", missing)}.");
        }

        if (isWinPeImage)
        {
            return (
                WindowsDetectionConfidence.PossibleInstallation,
                "Folder contains a Windows PE / WinRE image (InstallationType=WindowsPE) rather than a full offline Windows OS.");
        }

        if (!hasSoftwareHive || !hasSystemHive)
        {
            var missingHive = !hasSoftwareHive ? "SOFTWARE" : "SYSTEM";
            return (
                WindowsDetectionConfidence.PossibleInstallation,
                $"Windows core folders exist, but Config\\{missingHive} hive is missing.");
        }

        if (!offlineMeta.HiveParsed)
        {
            var detail = string.IsNullOrWhiteSpace(offlineMeta.ErrorMessage)
                ? "offline SOFTWARE hive could not be parsed read-only"
                : offlineMeta.ErrorMessage;
            return (
                WindowsDetectionConfidence.PossibleInstallation,
                $"Windows structure and hives exist, but metadata verification is incomplete ({detail}).");
        }

        if (!hasDriverStore && !hasInf && !hasKernel)
        {
            return (
                WindowsDetectionConfidence.PossibleInstallation,
                "Registry hives exist, but DriverStore, INF, and ntoskrnl.exe were not found.");
        }

        return (
            WindowsDetectionConfidence.ValidInstallation,
            "Verified offline Windows installation (System32, Config\\SOFTWARE, Config\\SYSTEM, and driver/kernel structures present).");
    }

    private static WindowsInstallation CreateAccessDeniedInstallation(
        StoragePartition? partition,
        string windowsDir,
        bool isManual,
        string details)
    {
        return new WindowsInstallation
        {
            Id = $"{(isManual ? "manual" : "offline")}-denied-{windowsDir.ToLowerInvariant()}",
            IsCurrentWindows = false,
            IsManualSelection = isManual,
            Confidence = WindowsDetectionConfidence.AccessDenied,
            ConfidenceReason = $"Access denied inspecting '{windowsDir}': {details}",
            DiskNumber = partition?.DiskNumber,
            PartitionNumber = partition?.PartitionNumber,
            PartitionId = partition?.Id ?? string.Empty,
            PartitionDisplay = partition?.DisplayName ?? windowsDir,
            VolumeGuidPath = partition?.VolumeGuidPath ?? string.Empty,
            SystemInfo = new WindowsSystemInformation
            {
                WindowsDirectory = windowsDir,
                InstallationPath = windowsDir,
                SystemDrive = partition?.DriveLetter ?? "Unavailable"
            }
        };
    }

    private static WindowsInstallation CreateInvalidManualInstallation(
        string folderPath,
        WindowsDetectionConfidence confidence,
        string reason)
    {
        return new WindowsInstallation
        {
            Id = $"manual-invalid-{folderPath.ToLowerInvariant()}",
            IsCurrentWindows = false,
            IsManualSelection = true,
            Confidence = confidence,
            ConfidenceReason = reason,
            PartitionDisplay = string.IsNullOrWhiteSpace(folderPath) ? "Manual Selection" : folderPath,
            SystemInfo = new WindowsSystemInformation
            {
                WindowsDirectory = string.IsNullOrWhiteSpace(folderPath) ? "Unavailable" : folderPath,
                InstallationPath = string.IsNullOrWhiteSpace(folderPath) ? "Unavailable" : folderPath,
                SystemDrive = !string.IsNullOrWhiteSpace(folderPath)
                    ? (Path.GetPathRoot(folderPath)?.TrimEnd('\\') ?? "Unavailable")
                    : "Unavailable"
            }
        };
    }

    private static StoragePartition? FindMatchingPartition(
        IReadOnlyList<StoragePartition>? partitions,
        string systemDrive,
        string windowsDir)
    {
        if (partitions is null || partitions.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(systemDrive))
        {
            var match = partitions.FirstOrDefault(p =>
                string.Equals(p.DriveLetter.TrimEnd('\\'), systemDrive.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        var winRoot = NormalizePath(Path.GetPathRoot(windowsDir));
        return partitions.FirstOrDefault(p =>
            !string.IsNullOrWhiteSpace(p.RootPath) &&
            string.Equals(NormalizePath(p.RootPath), winRoot, StringComparison.OrdinalIgnoreCase));
    }

    private static bool LooksLikeSetupOrRecoveryMedia(string rootPath) =>
        LooksLikeSetupMedia(rootPath) ||
        SafeFileExists(Path.Combine(rootPath, "Recovery", "WindowsRE", "winre.wim"));

    private static bool LooksLikeSetupMedia(string rootPath)
    {
        var hasSourcesWim = SafeFileExists(Path.Combine(rootPath, "sources", "boot.wim")) ||
                            SafeFileExists(Path.Combine(rootPath, "sources", "install.wim")) ||
                            SafeFileExists(Path.Combine(rootPath, "sources", "install.esd"));
        var hasRootSetup = SafeFileExists(Path.Combine(rootPath, "setup.exe"));
        return hasSourcesWim || (hasRootSetup && SafeDirectoryExists(Path.Combine(rootPath, "sources")));
    }

    private static string NormalizeProductName(string productName, string buildNumber)
    {
        if (string.IsNullOrWhiteSpace(productName))
        {
            return string.Empty;
        }

        if (int.TryParse(buildNumber, out var build) && build >= 22000 &&
            productName.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase))
        {
            return "Windows 11" + productName["Windows 10".Length..];
        }

        return productName;
    }

    private static string FormatBuildWithUbr(string buildNumber, uint? ubr)
    {
        if (string.IsNullOrWhiteSpace(buildNumber))
        {
            return string.Empty;
        }

        return ubr.HasValue ? $"{buildNumber}.{ubr.Value}" : buildNumber;
    }

    private static string FormatVersionString(uint? major, uint? minor, string buildWithUbr, string fallbackVersion)
    {
        if (major.HasValue && minor.HasValue && !string.IsNullOrWhiteSpace(buildWithUbr))
        {
            return $"{major.Value}.{minor.Value}.{buildWithUbr}";
        }

        return FirstNonEmpty(fallbackVersion, buildWithUbr, "Unavailable");
    }

    private static string ExtractBuildFromVersion(string fileVersion)
    {
        if (string.IsNullOrWhiteSpace(fileVersion))
        {
            return string.Empty;
        }

        var parts = fileVersion.Split(['.', ' '], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 ? parts[2] : string.Empty;
    }

    private static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;

    private static string NormalizePath(string? path) =>
        string.IsNullOrWhiteSpace(path)
            ? string.Empty
            : path.Trim().TrimEnd('\\');

    private static bool SafeDirectoryExists(string path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    private static bool SafeFileExists(string path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && File.Exists(path);
        }
        catch
        {
            return false;
        }
    }
}
