using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using ITShopSystemV1.App.Models;
using ITShopSystemV1.Core.Common;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Core.Mvvm;

namespace ITShopSystemV1.App.ViewModels;

/// <summary>
/// Application hub ViewModel presenting host hardware/manufacturer/BIOS details,
/// physical storage drives, partitions, BitLocker protection status, and registered modules.
/// </summary>
public sealed class HomeViewModel : ObservableObject, INavigableViewModel
{
    private readonly ISystemHardwareInfoService _hardwareInfoService;
    private readonly IStorageDiscoveryService _storageDiscoveryService;
    private readonly INavigationService _navigationService;
    private readonly IWindowService _windowService;
    private readonly IAppLogger _logger;

    private CancellationTokenSource? _activeScanCts;
    private int _scanGeneration;
    private StorageDiscoveryResult? _lastStorageResult;
    private IReadOnlyList<PartitionDisplayItem> _allOrphanPartitions = Array.Empty<PartitionDisplayItem>();

    private SystemHardwareInfo _hardwareInfo;
    private bool _isDetailedView;
    private bool _isLoadingStorage;
    private bool _hasCompletedStorageScan;
    private string _storageProgressMessage = "Preparing storage scan...";
    private string _lastRefreshedText = "Not scanned yet";
    private bool _showSystemPartitions = true;

    private string _totalDisksText = "—";
    private string _totalDisksSubtext = "Scanning physical drives...";
    private string _compactPhysicalDisksSummary = "Scanning...";
    private string _compactFreeSpaceHint = string.Empty;
    private string _compactOrphanSummaryText = string.Empty;
    private string _totalCapacityText = "—";
    private string _totalCapacitySubtext = "Calculating capacity...";
    private string _totalPartitionsText = "—";
    private string _totalPartitionsSubtext = "Enumerating partitions...";
    private string _bitLockerSummaryTitle = "Checking...";
    private string _bitLockerSummarySubtext = "Inspecting volume protection";
    private BitLockerStatus _overallBitLockerStatus = BitLockerStatus.Unknown;

    private bool _hasBitLockerAlert;
    private string _bitLockerAlertMessage = string.Empty;
    private bool _hasSmartAlert;
    private string _smartAlertMessage = string.Empty;
    private string _copyStatusText = string.Empty;

    public HomeViewModel(
        IModuleCatalog moduleCatalog,
        IEnvironmentInfoService environmentInfoService,
        ISystemHardwareInfoService hardwareInfoService,
        IStorageDiscoveryService storageDiscoveryService,
        INavigationService navigationService,
        IWindowService windowService,
        IAppLogger logger)
    {
        ArgumentNullException.ThrowIfNull(moduleCatalog);
        ArgumentNullException.ThrowIfNull(environmentInfoService);
        _hardwareInfoService = hardwareInfoService ?? throw new ArgumentNullException(nameof(hardwareInfoService));
        _storageDiscoveryService = storageDiscoveryService ?? throw new ArgumentNullException(nameof(storageDiscoveryService));
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
        _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        Modules = moduleCatalog.Modules;
        Environment = environmentInfoService.GetCurrentEnvironment();
        _hardwareInfo = ReadHardwareInfoSafely();

        Disks = new ObservableCollection<DiskDisplayItem>();
        OrphanPartitions = new ObservableCollection<PartitionDisplayItem>();
        StorageNotices = new ObservableCollection<string>();

        NavigateToModuleCommand = new AsyncRelayCommand(
            async (param, ct) =>
            {
                if (param is string routeKey && !string.IsNullOrWhiteSpace(routeKey))
                {
                    await _navigationService.NavigateToAsync(routeKey, null, ct);
                }
            },
            onException: ex => _logger.Error(ex, "Failed to navigate to module."));

        OpenModuleWindowCommand = new AsyncRelayCommand(
            async (param, ct) =>
            {
                if (param is string routeKey && !string.IsNullOrWhiteSpace(routeKey))
                {
                    await _windowService.OpenModuleWindowAsync(routeKey, null, ct);
                }
            },
            onException: ex => _logger.Error(ex, "Failed to open module window."));

        RefreshCommand = new AsyncRelayCommand(
            ct => RefreshAllInternalAsync(refreshHardware: true, externalToken: ct),
            onException: ex => _logger.Error(ex, "Failed to refresh Home system dashboard."));

        CancelRefreshCommand = new RelayCommand(
            CancelActiveScan,
            () => IsLoadingStorage);

        CopySummaryCommand = new RelayCommand(() =>
            CopyTextToClipboard(BuildFullDiagnosticReport(), "Full report copied"));

        CopySerialCommand = new RelayCommand(
            () => CopyTextToClipboard(HardwareInfo.SerialNumber, $"{HardwareInfo.SerialNumberLabel} copied"),
            () => HasSerialNumber);

        CopyValueCommand = new RelayCommand(param =>
        {
            if (param is string value &&
                !string.IsNullOrWhiteSpace(value) &&
                !string.Equals(value, "Not reported", StringComparison.OrdinalIgnoreCase))
            {
                CopyTextToClipboard(value, "Copied to clipboard");
            }
        });

        ExpandAllDisksCommand = new RelayCommand(() => SetAllDisksExpanded(true), () => HasDisks);
        CollapseAllDisksCommand = new RelayCommand(() => SetAllDisksExpanded(false), () => HasDisks);
        ShowSummaryViewCommand = new RelayCommand(() => IsDetailedView = false);
        ShowDetailedViewCommand = new RelayCommand(() => IsDetailedView = true);
        ToggleViewModeCommand = new RelayCommand(() => IsDetailedView = !IsDetailedView);
    }

    public string ApplicationName => AppConstants.ApplicationName;
    public IReadOnlyList<ModuleDescriptor> Modules { get; }
    public EnvironmentInfo Environment { get; }

    public ObservableCollection<DiskDisplayItem> Disks { get; }
    public ObservableCollection<PartitionDisplayItem> OrphanPartitions { get; }
    public ObservableCollection<string> StorageNotices { get; }

    public SystemHardwareInfo HardwareInfo
    {
        get => _hardwareInfo;
        private set
        {
            if (SetProperty(ref _hardwareInfo, value))
            {
                NotifyHardwareDerivedPropertiesChanged();
                CopySerialCommand.RaiseCanExecuteChanged();
            }
        }
    }

    // Derived Hardware Header / KPI properties
    public string DeviceHeadline => HardwareInfo.DisplayHeadline;

    public string DeviceMetaSubtitle =>
        $"{Environment.OperatingSystemDescription} • {Environment.MachineName} • {Environment.Architecture} • {(Environment.IsElevated ? "Administrator" : "Standard User")}";

    public string RuntimeModeBadgeText => Environment.IsWinPE ? "WinPE" : "Windows";

    public string VendorBadgeText => string.IsNullOrWhiteSpace(HardwareInfo.VendorProfileName)
        ? "OEM"
        : HardwareInfo.VendorProfileName;

    public string ManufacturerSubtext
    {
        get
        {
            var parts = new[] { HardwareInfo.ChassisType, HardwareInfo.SystemFamily }
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToArray();
            return parts.Length > 0 ? string.Join(" • ", parts) : HardwareInfo.VendorProfileName;
        }
    }

    public string ModelSubtext
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(HardwareInfo.SystemVersion) &&
                !string.Equals(HardwareInfo.SystemVersion, HardwareInfo.Model, StringComparison.OrdinalIgnoreCase))
            {
                return HardwareInfo.SystemVersion;
            }

            if (!string.IsNullOrWhiteSpace(HardwareInfo.SystemSku))
            {
                return $"SKU: {HardwareInfo.SystemSku}";
            }

            if (!string.IsNullOrWhiteSpace(HardwareInfo.BaseBoardProduct))
            {
                return $"Board: {HardwareInfo.BaseBoardProduct}";
            }

            return "System product model";
        }
    }

    public string BiosSubtext
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(HardwareInfo.BiosReleaseDate))
            {
                parts.Add(HardwareInfo.BiosReleaseDate);
            }

            if (HardwareInfo.BootMode != FirmwareBootMode.Unknown)
            {
                parts.Add(HardwareInfo.DisplayBootMode);
            }

            return parts.Count > 0 ? string.Join(" • ", parts) : HardwareInfo.DisplayBiosVendor;
        }
    }

    public string SerialSubtext
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(HardwareInfo.ExpressServiceCode))
            {
                return $"Express: {HardwareInfo.ExpressServiceCode}";
            }

            if (!string.IsNullOrWhiteSpace(HardwareInfo.AssetTag))
            {
                return $"Asset: {HardwareInfo.AssetTag}";
            }

            return HasSerialNumber ? "Click to copy" : "Unavailable in SMBIOS";
        }
    }

    public bool HasSerialNumber => !string.IsNullOrWhiteSpace(HardwareInfo.SerialNumber);
    public bool IsSecureBootEnabled => HardwareInfo.SecureBootEnabled == true;
    public bool IsSecureBootDisabled => HardwareInfo.SecureBootEnabled == false;
    public bool HasSecureBootState => HardwareInfo.SecureBootEnabled.HasValue;
    public bool HasMemoryInfo => HardwareInfo.TotalPhysicalMemoryBytes > 0;

    /// <summary>
    /// Controls whether the Home screen shows full technical details (true) or the default compact summary cards (false).
    /// </summary>
    public bool IsDetailedView
    {
        get => _isDetailedView;
        set
        {
            if (SetProperty(ref _isDetailedView, value))
            {
                OnPropertyChanged(nameof(IsSummaryView));
            }
        }
    }

    public bool IsSummaryView
    {
        get => !_isDetailedView;
        set => IsDetailedView = !value;
    }

    public string CompactRamFreeHint =>
        HardwareInfo.TotalPhysicalMemoryBytes > 0 && HardwareInfo.AvailablePhysicalMemoryBytes.HasValue
            ? $"{StoragePartition.FormatSize(HardwareInfo.AvailablePhysicalMemoryBytes.Value)} free"
            : string.Empty;

    public bool HasCompactRamFreeHint => !string.IsNullOrWhiteSpace(CompactRamFreeHint);

    public string CompactBiosFooterText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(HardwareInfo.BiosVersion))
            {
                parts.Add($"BIOS {HardwareInfo.BiosVersion}");
            }

            if (!string.IsNullOrWhiteSpace(HardwareInfo.SerialNumber))
            {
                parts.Add($"S/N {HardwareInfo.SerialNumber}");
            }

            return string.Join("  •  ", parts);
        }
    }

    public bool HasCompactBiosFooter => !string.IsNullOrWhiteSpace(CompactBiosFooterText);

    public string CompactPhysicalDisksSummary
    {
        get => _compactPhysicalDisksSummary;
        private set => SetProperty(ref _compactPhysicalDisksSummary, value);
    }

    public string CompactFreeSpaceHint
    {
        get => _compactFreeSpaceHint;
        private set
        {
            if (SetProperty(ref _compactFreeSpaceHint, value))
            {
                OnPropertyChanged(nameof(HasCompactFreeSpaceHint));
            }
        }
    }

    public bool HasCompactFreeSpaceHint => !string.IsNullOrWhiteSpace(CompactFreeSpaceHint);

    public string CompactOrphanSummaryText
    {
        get => _compactOrphanSummaryText;
        private set
        {
            if (SetProperty(ref _compactOrphanSummaryText, value))
            {
                OnPropertyChanged(nameof(HasCompactOrphanSummary));
            }
        }
    }

    public bool HasCompactOrphanSummary => !string.IsNullOrWhiteSpace(CompactOrphanSummaryText);

    public string SecureBootBadgeText => HardwareInfo.SecureBootEnabled switch
    {
        true => "Secure Boot On",
        false => "Secure Boot Off",
        null => HardwareInfo.BootMode == FirmwareBootMode.LegacyBios ? "Legacy Mode" : "Secure Boot N/A"
    };

    public string DataSourcesSummary => HardwareInfo.DataSources.Count > 0
        ? $"Sources: {string.Join(" + ", HardwareInfo.DataSources)}"
        : "Sources: Limited";

    public string BiosReleaseAndEcText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(HardwareInfo.BiosMajorMinorRelease))
                parts.Add(HardwareInfo.BiosMajorMinorRelease);
            if (!string.IsNullOrWhiteSpace(HardwareInfo.EcFirmwareVersion))
                parts.Add($"EC {HardwareInfo.EcFirmwareVersion}");
            return parts.Count > 0 ? string.Join(" • ", parts) : "Not reported";
        }
    }

    public string BiosRomAndSmbiosText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(HardwareInfo.BiosRomSize))
                parts.Add(HardwareInfo.BiosRomSize);
            if (!string.IsNullOrWhiteSpace(HardwareInfo.SmbiosVersion))
                parts.Add($"SMBIOS {HardwareInfo.SmbiosVersion}");
            return parts.Count > 0 ? string.Join(" • ", parts) : "Not reported";
        }
    }

    // Storage & BitLocker State
    public bool IsLoadingStorage
    {
        get => _isLoadingStorage;
        private set
        {
            if (SetProperty(ref _isLoadingStorage, value))
            {
                CancelRefreshCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(ShowEmptyStorageState));
                OnPropertyChanged(nameof(ShowCompactDiskPlaceholder));
                OnPropertyChanged(nameof(CompactDiskPlaceholderText));
            }
        }
    }

    public bool HasCompletedStorageScan
    {
        get => _hasCompletedStorageScan;
        private set
        {
            if (SetProperty(ref _hasCompletedStorageScan, value))
            {
                OnPropertyChanged(nameof(ShowEmptyStorageState));
                OnPropertyChanged(nameof(ShowCompactDiskPlaceholder));
                OnPropertyChanged(nameof(CompactDiskPlaceholderText));
            }
        }
    }

    public bool HasDisks => Disks.Count > 0;
    public bool HasOrphanPartitions => OrphanPartitions.Count > 0;
    public bool HasStorageNotices => StorageNotices.Count > 0;
    public bool ShowEmptyStorageState => HasCompletedStorageScan && !IsLoadingStorage && !HasDisks && !HasOrphanPartitions;
    public bool ShowCompactDiskPlaceholder => !HasDisks && (IsLoadingStorage || !HasCompactOrphanSummary);
    public string CompactDiskPlaceholderText => IsLoadingStorage
        ? "Scanning physical disks and BitLocker status..."
        : (HasCompletedStorageScan
            ? "No physical disks were reported. Try Refresh or run as Administrator."
            : "Storage scan not completed. Click Refresh to scan.");

    public string StorageProgressMessage
    {
        get => _storageProgressMessage;
        private set => SetProperty(ref _storageProgressMessage, value);
    }

    public string LastRefreshedText
    {
        get => _lastRefreshedText;
        private set => SetProperty(ref _lastRefreshedText, value);
    }

    public bool ShowSystemPartitions
    {
        get => _showSystemPartitions;
        set
        {
            if (SetProperty(ref _showSystemPartitions, value))
            {
                ReapplyPartitionFilters();
            }
        }
    }

    public string TotalDisksText
    {
        get => _totalDisksText;
        private set => SetProperty(ref _totalDisksText, value);
    }

    public string TotalDisksSubtext
    {
        get => _totalDisksSubtext;
        private set => SetProperty(ref _totalDisksSubtext, value);
    }

    public string TotalCapacityText
    {
        get => _totalCapacityText;
        private set => SetProperty(ref _totalCapacityText, value);
    }

    public string TotalCapacitySubtext
    {
        get => _totalCapacitySubtext;
        private set => SetProperty(ref _totalCapacitySubtext, value);
    }

    public string TotalPartitionsText
    {
        get => _totalPartitionsText;
        private set => SetProperty(ref _totalPartitionsText, value);
    }

    public string TotalPartitionsSubtext
    {
        get => _totalPartitionsSubtext;
        private set => SetProperty(ref _totalPartitionsSubtext, value);
    }

    public string BitLockerSummaryTitle
    {
        get => _bitLockerSummaryTitle;
        private set => SetProperty(ref _bitLockerSummaryTitle, value);
    }

    public string BitLockerSummarySubtext
    {
        get => _bitLockerSummarySubtext;
        private set => SetProperty(ref _bitLockerSummarySubtext, value);
    }

    public BitLockerStatus OverallBitLockerStatus
    {
        get => _overallBitLockerStatus;
        private set => SetProperty(ref _overallBitLockerStatus, value);
    }

    public bool HasBitLockerAlert
    {
        get => _hasBitLockerAlert;
        private set => SetProperty(ref _hasBitLockerAlert, value);
    }

    public string BitLockerAlertMessage
    {
        get => _bitLockerAlertMessage;
        private set => SetProperty(ref _bitLockerAlertMessage, value);
    }

    public bool HasSmartAlert
    {
        get => _hasSmartAlert;
        private set => SetProperty(ref _hasSmartAlert, value);
    }

    public string SmartAlertMessage
    {
        get => _smartAlertMessage;
        private set => SetProperty(ref _smartAlertMessage, value);
    }

    public string CopyStatusText
    {
        get => _copyStatusText;
        private set
        {
            if (SetProperty(ref _copyStatusText, value))
            {
                OnPropertyChanged(nameof(HasCopyStatus));
            }
        }
    }

    public bool HasCopyStatus => !string.IsNullOrWhiteSpace(CopyStatusText);

    // Commands
    public AsyncRelayCommand NavigateToModuleCommand { get; }
    public AsyncRelayCommand OpenModuleWindowCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand CancelRefreshCommand { get; }
    public RelayCommand CopySummaryCommand { get; }
    public RelayCommand CopySerialCommand { get; }
    public RelayCommand CopyValueCommand { get; }
    public RelayCommand ExpandAllDisksCommand { get; }
    public RelayCommand CollapseAllDisksCommand { get; }
    public RelayCommand ShowSummaryViewCommand { get; }
    public RelayCommand ShowDetailedViewCommand { get; }
    public RelayCommand ToggleViewModeCommand { get; }

    public Task OnNavigatedToAsync(object? parameter = null, CancellationToken cancellationToken = default)
    {
        _logger.Debug("Home hub viewed ({ModuleCount} registered module(s)).", Modules.Count);

        // Kick off storage & BitLocker discovery asynchronously so application startup
        // and sidebar navigation remain instantaneous.
        if (!HasCompletedStorageScan && !IsLoadingStorage)
        {
            _ = StartInitialScanSafelyAsync();
        }

        return Task.CompletedTask;
    }

    public Task OnNavigatedFromAsync(CancellationToken cancellationToken = default)
    {
        CancelActiveScan();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Formats a clean plain-text diagnostic summary of device identity, BIOS, manufacturer details,
    /// physical drives, partitions, and BitLocker states for clipboard export.
    /// </summary>
    public string BuildFullDiagnosticReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{AppConstants.ApplicationName} — System Diagnostic Report");
        sb.AppendLine($"Generated          : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Machine Name       : {Environment.MachineName}");
        sb.AppendLine($"Runtime Mode       : {Environment.Mode} ({Environment.Architecture}, {(Environment.IsElevated ? "Administrator" : "Standard User")})");
        sb.AppendLine($"Operating System   : {Environment.OperatingSystemDescription}");
        sb.AppendLine();
        sb.AppendLine(HardwareInfo.FormatClipboardSummary());
        sb.AppendLine();
        sb.AppendLine("=== Storage Drives & BitLocker Status ===");

        if (_lastStorageResult is null)
        {
            sb.AppendLine("Storage scan has not completed yet.");
            return sb.ToString().TrimEnd();
        }

        if (_lastStorageResult.Disks.Count == 0 && _lastStorageResult.Partitions.Count == 0)
        {
            sb.AppendLine("No storage disks or partitions discovered.");
            return sb.ToString().TrimEnd();
        }

        foreach (var disk in _lastStorageResult.Disks)
        {
            var serialPart = string.IsNullOrWhiteSpace(disk.SerialNumber) ? "N/A" : disk.SerialNumber;
            var fwPart = string.IsNullOrWhiteSpace(disk.FirmwareRevision) ? "N/A" : disk.FirmwareRevision;
            var tempPart = disk.TemperatureCelsius.HasValue ? $", Temp: {disk.TemperatureCelsius.Value} C" : string.Empty;
            sb.AppendLine(
                $"Disk {disk.DiskNumber}: {disk.Model} | {disk.MediaTypeDisplayName} ({disk.BusType}) | {disk.PartitionStyle} | " +
                $"{StoragePartition.FormatSize(disk.TotalSizeBytes)} | S/N: {serialPart} | FW: {fwPart} | Health: {disk.HealthDisplayText}{tempPart}");

            foreach (var part in disk.Partitions)
            {
                AppendPartitionLine(sb, part);
            }
        }

        var assignedDiskNumbers = _lastStorageResult.Disks.Select(d => d.DiskNumber).ToHashSet();
        var orphans = _lastStorageResult.Partitions
            .Where(p => !p.DiskNumber.HasValue || !assignedDiskNumbers.Contains(p.DiskNumber.Value))
            .ToArray();

        if (orphans.Length > 0)
        {
            sb.AppendLine("Unassigned Volumes:");
            foreach (var part in orphans)
            {
                AppendPartitionLine(sb, part);
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static void AppendPartitionLine(StringBuilder sb, StoragePartition part)
    {
        var letter = part.HasDriveLetter ? part.DriveLetter : "(No Letter)";
        var label = string.IsNullOrWhiteSpace(part.VolumeLabel) ? part.PartitionTypeName : part.VolumeLabel;
        var fs = string.IsNullOrWhiteSpace(part.FileSystem) ? "Unmounted" : part.FileSystem;
        var size = StoragePartition.FormatSize(part.TotalSizeBytes);
        var space = part.FreeSpaceBytes.HasValue && part.UsedSpaceBytes.HasValue
            ? $"Used {StoragePartition.FormatSize(part.UsedSpaceBytes.Value)} / Free {StoragePartition.FormatSize(part.FreeSpaceBytes.Value)}"
            : "Space N/A";
        var bl = part.BitLocker is null
            ? "BitLocker: Unknown"
            : $"BitLocker: {part.BitLocker.ShortStatusText}" +
              (string.IsNullOrWhiteSpace(part.BitLocker.SummarySubtitle) ? string.Empty : $" ({part.BitLocker.SummarySubtitle})");

        sb.AppendLine($"  - P{part.PartitionNumber?.ToString() ?? "?"} {letter} [{label}] | {fs} | {size} | {space} | {bl}");
    }

    private async Task StartInitialScanSafelyAsync()
    {
        try
        {
            await RefreshAllInternalAsync(refreshHardware: false, externalToken: CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            // Expected if user navigates away before initial scan completes.
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Unhandled error during initial Home storage scan.");
        }
    }

    private async Task RefreshAllInternalAsync(bool refreshHardware, CancellationToken externalToken)
    {
        var generation = Interlocked.Increment(ref _scanGeneration);

        var newCts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        var token = newCts.Token;
        var previousCts = Interlocked.Exchange(ref _activeScanCts, newCts);
        CancelAndDisposeSafely(previousCts);

        RunOnUiThread(() =>
        {
            if (generation != Volatile.Read(ref _scanGeneration))
            {
                return;
            }

            IsLoadingStorage = true;
            StorageProgressMessage = refreshHardware
                ? "Refreshing hardware, storage drives, and BitLocker status..."
                : "Scanning disks, partitions, and BitLocker status...";
        });

        try
        {
            if (refreshHardware)
            {
                var updatedHardware = await _hardwareInfoService.GetSystemHardwareInfoAsync(token);
                if (generation == Volatile.Read(ref _scanGeneration) && !token.IsCancellationRequested)
                {
                    RunOnUiThread(() => HardwareInfo = updatedHardware);
                }
            }

            var progress = new Progress<WindowsDetectionProgress>(p =>
            {
                if (generation != Volatile.Read(ref _scanGeneration))
                {
                    return;
                }

                RunOnUiThread(() =>
                {
                    if (!string.IsNullOrWhiteSpace(p.Message))
                    {
                        StorageProgressMessage = p.Message;
                    }
                });
            });

            var result = await _storageDiscoveryService.DiscoverStorageAsync(progress, token);

            if (generation != Volatile.Read(ref _scanGeneration))
            {
                return;
            }

            RunOnUiThread(() =>
            {
                if (result.WasCancelled)
                {
                    StorageProgressMessage = "Storage scan cancelled.";
                    if (_lastStorageResult is null)
                    {
                        CompactPhysicalDisksSummary = "Scan cancelled";
                    }
                    return;
                }

                ApplyStorageResult(result);
                HasCompletedStorageScan = true;
                LastRefreshedText = $"Updated {DateTime.Now:HH:mm:ss}";
                StorageProgressMessage = $"Found {result.Disks.Count} disk(s) and {result.Partitions.Count} partition(s).";
            });
        }
        catch (OperationCanceledException)
        {
            if (generation == Volatile.Read(ref _scanGeneration))
            {
                RunOnUiThread(() =>
                {
                    StorageProgressMessage = "Storage scan cancelled.";
                    if (_lastStorageResult is null)
                    {
                        CompactPhysicalDisksSummary = "Scan cancelled";
                    }
                });
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Home storage discovery failed: {Message}", ex.Message);
            if (generation == Volatile.Read(ref _scanGeneration))
            {
                RunOnUiThread(() =>
                {
                    StorageNotices.Clear();
                    StorageNotices.Add($"Storage scan error: {ex.Message}");
                    OnPropertyChanged(nameof(HasStorageNotices));
                    StorageProgressMessage = "Storage scan failed.";
                    if (_lastStorageResult is null)
                    {
                        CompactPhysicalDisksSummary = "Unavailable (scan failed)";
                        BitLockerSummaryTitle = "Unavailable";
                    }
                    HasCompletedStorageScan = true;
                });
            }
        }
        finally
        {
            if (Interlocked.CompareExchange(ref _activeScanCts, null, newCts) == newCts)
            {
                newCts.Dispose();
            }

            if (generation == Volatile.Read(ref _scanGeneration))
            {
                RunOnUiThread(() => IsLoadingStorage = false);
            }
        }
    }

    private void ApplyStorageResult(StorageDiscoveryResult result)
    {
        _lastStorageResult = result;
        var currentSystemDrive = TryGetCurrentSystemDrive();

        Disks.Clear();
        foreach (var disk in result.Disks)
        {
            Disks.Add(DiskDisplayItem.FromCore(disk, currentSystemDrive, ShowSystemPartitions));
        }

        var mappedDiskNumbers = result.Disks.Select(d => d.DiskNumber).ToHashSet();
        _allOrphanPartitions = result.Partitions
            .Where(p => !p.DiskNumber.HasValue || !mappedDiskNumbers.Contains(p.DiskNumber.Value))
            .Select(p => PartitionDisplayItem.FromCore(p, currentSystemDrive))
            .ToArray();

        RefreshOrphanCollection();
        UpdateStorageKpisAndAlerts(result);

        OnPropertyChanged(nameof(HasDisks));
        OnPropertyChanged(nameof(ShowEmptyStorageState));
        OnPropertyChanged(nameof(ShowCompactDiskPlaceholder));
        OnPropertyChanged(nameof(CompactDiskPlaceholderText));
        ExpandAllDisksCommand.RaiseCanExecuteChanged();
        CollapseAllDisksCommand.RaiseCanExecuteChanged();
    }

    private void UpdateStorageKpisAndAlerts(StorageDiscoveryResult result)
    {
        // Disks KPI
        var diskCount = result.Disks.Count;
        TotalDisksText = diskCount == 1 ? "1 Disk" : $"{diskCount} Disks";
        if (diskCount == 0)
        {
            TotalDisksSubtext = "No physical disks reported";
            CompactPhysicalDisksSummary = "0 disks : 0 HDD, 0 SSD, 0 NVMe";
        }
        else
        {
            var internalCount = result.Disks.Count(d => !d.IsRemovable);
            var removableCount = diskCount - internalCount;
            var mediaSummary = result.Disks
                .GroupBy(d => d.MediaTypeDisplayName)
                .Select(g => $"{g.Count()} {g.Key}");
            var scopeSuffix = removableCount > 0 ? $" • {removableCount} removable" : string.Empty;
            TotalDisksSubtext = $"{string.Join(", ", mediaSummary)}{scopeSuffix}";
            if (internalCount == 0 && removableCount > 0)
            {
                TotalDisksSubtext = $"{removableCount} removable drive(s)";
            }

            CompactPhysicalDisksSummary = BuildCompactDiskBreakdown(result.Disks);
        }

        // Total Capacity KPI
        long totalDiskBytes = 0;
        foreach (var d in result.Disks)
        {
            if (d.TotalSizeBytes > 0)
            {
                totalDiskBytes = SafeAdd(totalDiskBytes, d.TotalSizeBytes);
            }
        }

        long totalFreeBytes = 0;
        var hasFreeMetrics = false;
        foreach (var p in result.Partitions)
        {
            if (p.IsAccessible && p.FreeSpaceBytes.HasValue && p.FreeSpaceBytes.Value >= 0)
            {
                totalFreeBytes = SafeAdd(totalFreeBytes, p.FreeSpaceBytes.Value);
                hasFreeMetrics = true;
            }
        }

        if (totalDiskBytes == 0 && result.Partitions.Count > 0)
        {
            foreach (var p in result.Partitions)
            {
                if (p.TotalSizeBytes > 0)
                {
                    totalDiskBytes = SafeAdd(totalDiskBytes, p.TotalSizeBytes);
                }
            }
        }

        TotalCapacityText = totalDiskBytes > 0 ? StoragePartition.FormatSize(totalDiskBytes) : "—";
        TotalCapacitySubtext = hasFreeMetrics
            ? $"{StoragePartition.FormatSize(totalFreeBytes)} free across mounted volumes"
            : "Mounted free space unavailable";
        CompactFreeSpaceHint = hasFreeMetrics
            ? $"{StoragePartition.FormatSize(totalFreeBytes)} free"
            : string.Empty;

        var mappedNumbers = result.Disks.Select(d => d.DiskNumber).ToHashSet();
        var orphanVols = result.Partitions
            .Where(p => !p.DiskNumber.HasValue || !mappedNumbers.Contains(p.DiskNumber.Value))
            .ToArray();
        CompactOrphanSummaryText = orphanVols.Length == 0
            ? string.Empty
            : string.Join("  •  ", orphanVols.Select(p =>
            {
                var label = p.HasDriveLetter ? p.DriveLetter : (string.IsNullOrWhiteSpace(p.VolumeLabel) ? "Unlettered" : p.VolumeLabel);
                var fs = string.IsNullOrWhiteSpace(p.FileSystem) ? "RAW" : p.FileSystem;
                var size = StoragePartition.FormatSize(p.TotalSizeBytes);
                return $"{label} ({fs}, {size})";
            }));

        // Partitions KPI
        var partCount = result.Partitions.Count;
        var mountedCount = result.Partitions.Count(p => p.IsAccessible && p.HasDriveLetter);
        var unmountedCount = partCount - mountedCount;
        TotalPartitionsText = partCount == 1 ? "1 Partition" : $"{partCount} Partitions";
        TotalPartitionsSubtext = partCount == 0
            ? "No partitions detected"
            : $"{mountedCount} mounted • {unmountedCount} unlettered / system";

        // BitLocker KPI & Alert Banner
        var lockedParts = result.Partitions.Where(p => p.BitLockerStatus == BitLockerStatus.Locked).ToArray();
        var protectedParts = result.Partitions.Where(p => p.BitLockerStatus == BitLockerStatus.Protected).ToArray();
        var suspendedParts = result.Partitions.Where(p => p.BitLockerStatus == BitLockerStatus.Suspended).ToArray();
        var waitingParts = result.Partitions.Where(p => p.BitLockerStatus == BitLockerStatus.WaitingForActivation).ToArray();
        var inProgressParts = result.Partitions.Where(p =>
            p.BitLockerStatus is BitLockerStatus.Encrypting or BitLockerStatus.Decrypting).ToArray();
        var encryptedRawParts = result.Partitions.Where(p => p.BitLockerStatus == BitLockerStatus.Encrypted).ToArray();
        var offParts = result.Partitions.Where(p => p.BitLockerStatus == BitLockerStatus.Off).ToArray();
        var unknownParts = result.Partitions.Where(p => p.BitLockerStatus == BitLockerStatus.Unknown).ToArray();

        var totalActive = lockedParts.Length + protectedParts.Length + suspendedParts.Length +
                          waitingParts.Length + inProgressParts.Length + encryptedRawParts.Length;

        if (lockedParts.Length > 0)
        {
            OverallBitLockerStatus = BitLockerStatus.Locked;
            BitLockerSummaryTitle = $"{lockedParts.Length} Locked";
            BitLockerSummarySubtext = totalActive > lockedParts.Length
                ? $"{totalActive} total BitLocker partition(s)"
                : "Recovery key required to access";
            HasBitLockerAlert = true;
            var names = string.Join(", ", lockedParts.Select(FormatShortPartitionName));
            BitLockerAlertMessage =
                $"BitLocker LOCKED detected on {lockedParts.Length} partition(s) ({names}). " +
                "Verify the customer has their 48-digit BitLocker recovery key before modifying BIOS, TPM, or reinstalling Windows.";
        }
        else if (totalActive > 0)
        {
            OverallBitLockerStatus = protectedParts.Length > 0
                ? BitLockerStatus.Protected
                : (suspendedParts.Length > 0
                    ? BitLockerStatus.Suspended
                    : (waitingParts.Length > 0
                        ? BitLockerStatus.WaitingForActivation
                        : (inProgressParts.Length > 0 ? inProgressParts[0].BitLockerStatus : BitLockerStatus.Encrypted)));

            BitLockerSummaryTitle = totalActive == 1 ? "1 Encrypted" : $"{totalActive} Encrypted";

            var detailParts = new List<string>();
            if (protectedParts.Length > 0) detailParts.Add($"{protectedParts.Length} on");
            if (suspendedParts.Length > 0) detailParts.Add($"{suspendedParts.Length} suspended");
            if (waitingParts.Length > 0) detailParts.Add($"{waitingParts.Length} waiting");
            if (inProgressParts.Length > 0) detailParts.Add($"{inProgressParts.Length} converting");
            if (encryptedRawParts.Length > 0) detailParts.Add($"{encryptedRawParts.Length} header detected");
            BitLockerSummarySubtext = string.Join(" • ", detailParts);

            var activeNames = string.Join(", ", result.Partitions.Where(p => p.IsBitLockerActive).Select(FormatShortPartitionName));
            HasBitLockerAlert = true;
            BitLockerAlertMessage =
                $"BitLocker is active on {totalActive} partition(s) ({activeNames}). " +
                "Suspend BitLocker or back up the recovery key before BIOS updates, motherboard swaps, or OS servicing.";
        }
        else if (offParts.Length > 0 && unknownParts.Length == 0)
        {
            OverallBitLockerStatus = BitLockerStatus.Off;
            BitLockerSummaryTitle = "No BitLocker";
            BitLockerSummarySubtext = $"All {offParts.Length} data volume(s) decrypted";
            HasBitLockerAlert = false;
            BitLockerAlertMessage = string.Empty;
        }
        else if (offParts.Length > 0)
        {
            OverallBitLockerStatus = BitLockerStatus.Off;
            BitLockerSummaryTitle = "None Detected";
            BitLockerSummarySubtext = $"{offParts.Length} off • {unknownParts.Length} unverified";
            HasBitLockerAlert = false;
            BitLockerAlertMessage = string.Empty;
        }
        else if (partCount == 0)
        {
            OverallBitLockerStatus = BitLockerStatus.Unknown;
            BitLockerSummaryTitle = "No Volumes";
            BitLockerSummarySubtext = "No partitions to check";
            HasBitLockerAlert = false;
            BitLockerAlertMessage = string.Empty;
        }
        else if (unknownParts.Length == 0)
        {
            OverallBitLockerStatus = BitLockerStatus.NotApplicable;
            BitLockerSummaryTitle = "N/A";
            BitLockerSummarySubtext = "Only system/reserved partitions";
            HasBitLockerAlert = false;
            BitLockerAlertMessage = string.Empty;
        }
        else
        {
            OverallBitLockerStatus = BitLockerStatus.Unknown;
            BitLockerSummaryTitle = "Unverified";
            BitLockerSummarySubtext = Environment.IsElevated
                ? $"{unknownParts.Length} partition(s) unknown"
                : "Run as Administrator for full scan";
            HasBitLockerAlert = false;
            BitLockerAlertMessage = string.Empty;
        }

        // SMART Health Warning Banner
        var failingDisks = result.Disks.Where(d => d.SmartPredictFailure == true).ToArray();
        HasSmartAlert = failingDisks.Length > 0;
        SmartAlertMessage = HasSmartAlert
            ? $"SMART Failure Predicted on: {string.Join(", ", failingDisks.Select(d => $"Disk {d.DiskNumber} ({d.Model})"))}. Back up customer data immediately!"
            : string.Empty;

        // Diagnostic notices
        StorageNotices.Clear();
        foreach (var err in result.Errors)
        {
            StorageNotices.Add(err);
        }

        foreach (var warn in result.Warnings)
        {
            StorageNotices.Add(warn);
        }

        foreach (var hwWarn in HardwareInfo.Warnings)
        {
            StorageNotices.Add(hwWarn);
        }

        if (!Environment.IsElevated && unknownParts.Length > 0)
        {
            StorageNotices.Add(
                $"Running as Standard User: {unknownParts.Length} partition(s) could not be fully verified for BitLocker/raw layout. Restart as Administrator for complete inspection.");
        }

        OnPropertyChanged(nameof(HasStorageNotices));
    }

    private void ReapplyPartitionFilters()
    {
        foreach (var disk in Disks)
        {
            disk.ApplyPartitionFilter(ShowSystemPartitions);
        }

        RefreshOrphanCollection();
        OnPropertyChanged(nameof(ShowEmptyStorageState));
    }

    private void RefreshOrphanCollection()
    {
        OrphanPartitions.Clear();
        foreach (var item in _allOrphanPartitions)
        {
            if (ShowSystemPartitions || !item.IsSystemOrUnmounted)
            {
                OrphanPartitions.Add(item);
            }
        }

        OnPropertyChanged(nameof(HasOrphanPartitions));
    }

    private void SetAllDisksExpanded(bool expanded)
    {
        foreach (var disk in Disks)
        {
            disk.IsExpanded = expanded;
        }
    }

    private void CancelActiveScan()
    {
        var cts = Interlocked.Exchange(ref _activeScanCts, null);
        CancelAndDisposeSafely(cts);
    }

    private SystemHardwareInfo ReadHardwareInfoSafely()
    {
        try
        {
            return _hardwareInfoService.GetSystemHardwareInfo();
        }
        catch (Exception ex)
        {
            _logger.Warning("Initial hardware info lookup failed: {Message}", ex.Message);
            return new SystemHardwareInfo
            {
                Warnings = [$"Hardware inspection warning: {ex.Message}"]
            };
        }
    }

    private void CopyTextToClipboard(string text, string confirmation)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            if (Application.Current is not null)
            {
                Clipboard.SetText(text);
            }

            CopyStatusText = confirmation;
            _ = ClearCopyStatusAfterDelayAsync(confirmation);
        }
        catch (Exception ex)
        {
            _logger.Warning("Clipboard copy failed: {Message}", ex.Message);
            CopyStatusText = "Clipboard unavailable";
        }
    }

    private async Task ClearCopyStatusAfterDelayAsync(string expectedText)
    {
        try
        {
            await Task.Delay(2500);
            RunOnUiThread(() =>
            {
                if (string.Equals(CopyStatusText, expectedText, StringComparison.Ordinal))
                {
                    CopyStatusText = string.Empty;
                }
            });
        }
        catch
        {
            // Ignore shutdown timing errors.
        }
    }

    private void NotifyHardwareDerivedPropertiesChanged()
    {
        OnPropertyChanged(nameof(DeviceHeadline));
        OnPropertyChanged(nameof(VendorBadgeText));
        OnPropertyChanged(nameof(ManufacturerSubtext));
        OnPropertyChanged(nameof(ModelSubtext));
        OnPropertyChanged(nameof(BiosSubtext));
        OnPropertyChanged(nameof(SerialSubtext));
        OnPropertyChanged(nameof(HasSerialNumber));
        OnPropertyChanged(nameof(IsSecureBootEnabled));
        OnPropertyChanged(nameof(IsSecureBootDisabled));
        OnPropertyChanged(nameof(HasSecureBootState));
        OnPropertyChanged(nameof(HasMemoryInfo));
        OnPropertyChanged(nameof(CompactRamFreeHint));
        OnPropertyChanged(nameof(HasCompactRamFreeHint));
        OnPropertyChanged(nameof(CompactBiosFooterText));
        OnPropertyChanged(nameof(HasCompactBiosFooter));
        OnPropertyChanged(nameof(SecureBootBadgeText));
        OnPropertyChanged(nameof(DataSourcesSummary));
        OnPropertyChanged(nameof(BiosReleaseAndEcText));
        OnPropertyChanged(nameof(BiosRomAndSmbiosText));
    }

    private static string BuildCompactDiskBreakdown(IReadOnlyList<StorageDisk> disks)
    {
        int hdd = 0, ssd = 0, nvme = 0, removable = 0, virt = 0, other = 0;

        foreach (var d in disks)
        {
            if (d.MediaType == StorageMediaType.NvmeSsd || d.BusType == StorageBusType.Nvme)
            {
                nvme++;
            }
            else if (d.MediaType == StorageMediaType.Ssd)
            {
                ssd++;
            }
            else if (d.MediaType == StorageMediaType.Hdd)
            {
                hdd++;
            }
            else if (d.MediaType == StorageMediaType.Removable || d.IsRemovable)
            {
                removable++;
            }
            else if (d.MediaType == StorageMediaType.Virtual || d.BusType == StorageBusType.Virtual)
            {
                virt++;
            }
            else
            {
                other++;
            }
        }

        var parts = new List<string>
        {
            $"{hdd} HDD",
            $"{ssd} SSD",
            $"{nvme} NVMe"
        };

        if (removable > 0) parts.Add($"{removable} Removable");
        if (virt > 0) parts.Add($"{virt} Virtual");
        if (other > 0) parts.Add($"{other} Other");

        var noun = disks.Count == 1 ? "disk" : "disks";
        return $"{disks.Count} {noun} : {string.Join(", ", parts)}";
    }

    private static string FormatShortPartitionName(StoragePartition part)
    {
        if (part.HasDriveLetter)
        {
            return part.DriveLetter;
        }

        if (part.DiskNumber.HasValue && part.PartitionNumber.HasValue)
        {
            return $"Disk {part.DiskNumber.Value} P{part.PartitionNumber.Value}";
        }

        return !string.IsNullOrWhiteSpace(part.VolumeLabel) ? part.VolumeLabel : "Unlettered volume";
    }

    private static string? TryGetCurrentSystemDrive()
    {
        try
        {
            var sysDir = System.Environment.SystemDirectory;
            return string.IsNullOrWhiteSpace(sysDir) ? null : Path.GetPathRoot(sysDir);
        }
        catch
        {
            return null;
        }
    }

    private static long SafeAdd(long a, long b) =>
        a > long.MaxValue - b ? long.MaxValue : a + b;

    private static void CancelAndDisposeSafely(CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            cts.Dispose();
        }
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        try
        {
            dispatcher.Invoke(action);
        }
        catch (TaskCanceledException)
        {
            // Application shutting down.
        }
    }
}
