using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using ITShopSystemV1.Core.Common;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Core.Mvvm;
using ITShopSystemV1.Modules.Drivers.Commands;
using ITShopSystemV1.Modules.Drivers.Interfaces;
using ITShopSystemV1.Modules.Drivers.Models;

namespace ITShopSystemV1.Modules.Drivers.ViewModels;

/// <summary>
/// ViewModel driving the Drivers Management workspace.
/// Coordinates real storage discovery, current/offline Windows detection, manual folder validation,
/// scan status, clickable statistics, multi-facet filtering, package details, extraction options, and Activity Log.
/// </summary>
public sealed class DriversWorkspaceViewModel : ObservableObject, INavigableViewModel
{
    private readonly IAppLogger _logger;
    private readonly IEnvironmentInfoService _environmentInfoService;
    private readonly IStorageDiscoveryService _storageDiscoveryService;
    private readonly IWindowsDetectionService _windowsDetectionService;
    private readonly IDriverScanningService _driverScanningService;
    private readonly IDriverExtractionService _driverExtractionService;
    private readonly IDriverRestorationService _driverRestorationService;
    private readonly IFolderPickerService _folderPickerService;
    private readonly IFolderLauncherService _folderLauncherService;
    private readonly ISaveFilePickerService _saveFilePickerService;
    private readonly IClipboardService _clipboardService;
    private readonly IUserConfirmationService _userConfirmationService;

    private EnvironmentInfo _environmentInfo;
    private DriverScanMode _selectedScanMode = DriverScanMode.CurrentWindows;
    private StoragePartitionItem? _selectedPartition;
    private WindowsInstallationItem? _selectedInstallation;
    private WindowsInstallationItem? _currentInstallation;
    private WindowsInstallationItem? _manualInstallation;
    private List<WindowsInstallationItem> _allOfflineInstallations = [];
    private string _manualWindowsPath = string.Empty;

    private CancellationTokenSource? _detectionCts;
    private CancellationTokenSource? _partitionRefreshCts;
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _extractionCts;
    private CancellationTokenSource? _restorationCts;
    private bool _isDetecting;
    private bool _isScanning;
    private bool _isExtracting;
    private bool _isRestoring;
    private bool _isLoadingBackup;
    private DriversWorkspaceTab _activeWorkspaceTab = DriversWorkspaceTab.InspectAndExtract;
    private bool _hasCompletedInitialDetection;
    private bool _hasCompletedScan;
    private string _lastScannedTargetPath = string.Empty;
    private bool _suppressPartitionChangeHandler;

    private double _scanProgress;
    private string _elapsedTimeText = "00:00:00";
    private string _scanStatusText = "Ready";
    private string _currentOperationText = "Select a validated Windows target and click Start Scan";

    private string _searchText = string.Empty;
    private DriverCategory _selectedCategory = DriverCategory.All;
    private string _selectedManufacturer = DriverFilterCriteria.AllOption;
    private string _selectedArchitecture = DriverFilterCriteria.AllOption;
    private DriverAnalysisStatus _selectedStatus = DriverAnalysisStatus.All;
    private string _selectedSource = DriverFilterCriteria.AllOption;

    private DriverPackageItem? _selectedDriver;
    private bool _isDetailsVisible = true;
    private bool _isStatisticsExpanded = true;
    private bool _isFiltersExpanded = true;
    private bool _isActivityLogExpanded = true;
    private bool _isUpdatingSelectionBatch;

    private string _destinationFolder;
    private bool _preservePackageStructure = true;
    private bool _verifyExtractedFiles = true;
    private bool _includeInboxDrivers;
    private bool _keepLatestVersionOnly;
    private bool _activeDriversOnly;
    private bool _openFolderOnCompletion;
    private DriverCategory _selectedExtractionCategory = DriverCategory.Display;
    private int _extractionTotalCount;
    private int _extractionProcessedCount;
    private int _extractionSucceededCount;
    private int _extractionFailedCount;
    private int _extractionSkippedCount;
    private int _extractionCategoriesCount;
    private int _extractionVerifiedCount;
    private int _extractionIncompleteCount;
    private int _extractionDuplicatesAvoidedCount;
    private string _extractionBackupLocationText = string.Empty;
    private bool _hasExtractionSummary;
    private string _extractionSummaryText = string.Empty;

    // Phase 6: Driver Restoration state
    private string _restoreBackupPath = string.Empty;
    private DriverBackupDiscoveryResult? _loadedBackupDiscovery;
    private BackupPackageItem? _selectedBackupPackage;
    private string _restoreSearchText = string.Empty;
    private DriverCategory _restoreCategoryFilter = DriverCategory.All;
    private string _restoreCompatibilityFilter = DriverFilterCriteria.AllOption;
    private DriverCategory _restoreSelectedCategory = DriverCategory.Display;
    private bool _skipOlderDriversOnRestore = true;
    private bool _skipUnsignedOnRestore = true;
    private bool _verifySha256OnRestore = true;
    private bool _isUpdatingBackupSelectionBatch;
    private double _restorationProgress;
    private string _restorationStatusText = "Ready";
    private string _restorationSummaryText = string.Empty;
    private bool _hasRestorationSummary;
    private int _restorationTotalCount;
    private int _restorationProcessedCount;
    private int _restorationInstalledCount;
    private int _restorationAddedOfflineCount;
    private int _restorationSkippedCount;
    private int _restorationFailedCount;
    private int _restorationAttentionCount;

    public DriversWorkspaceViewModel(
        IAppLogger logger,
        IEnvironmentInfoService environmentInfoService,
        IStorageDiscoveryService storageDiscoveryService,
        IWindowsDetectionService windowsDetectionService,
        IDriverScanningService driverScanningService,
        IDriverExtractionService driverExtractionService,
        IDriverRestorationService driverRestorationService,
        IFolderPickerService folderPickerService,
        IFolderLauncherService folderLauncherService,
        ISaveFilePickerService saveFilePickerService,
        IClipboardService clipboardService,
        IUserConfirmationService userConfirmationService)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _environmentInfoService = environmentInfoService ?? throw new ArgumentNullException(nameof(environmentInfoService));
        _storageDiscoveryService = storageDiscoveryService ?? throw new ArgumentNullException(nameof(storageDiscoveryService));
        _windowsDetectionService = windowsDetectionService ?? throw new ArgumentNullException(nameof(windowsDetectionService));
        _driverScanningService = driverScanningService ?? throw new ArgumentNullException(nameof(driverScanningService));
        _driverExtractionService = driverExtractionService ?? throw new ArgumentNullException(nameof(driverExtractionService));
        _driverRestorationService = driverRestorationService ?? throw new ArgumentNullException(nameof(driverRestorationService));
        _folderPickerService = folderPickerService ?? throw new ArgumentNullException(nameof(folderPickerService));
        _folderLauncherService = folderLauncherService ?? throw new ArgumentNullException(nameof(folderLauncherService));
        _saveFilePickerService = saveFilePickerService ?? throw new ArgumentNullException(nameof(saveFilePickerService));
        _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
        _userConfirmationService = userConfirmationService ?? throw new ArgumentNullException(nameof(userConfirmationService));

        _environmentInfo = _environmentInfoService.GetCurrentEnvironment();
        _destinationFolder = ResolveDefaultDestinationFolder();

        AvailablePartitions = new ObservableCollection<StoragePartitionItem>();
        AvailableInstallations = new ObservableCollection<WindowsInstallationItem>();
        AllDrivers = new ObservableCollection<DriverPackageItem>();
        FilteredDrivers = new ObservableCollection<DriverPackageItem>();
        ManufacturerOptions = new ObservableCollection<string> { DriverFilterCriteria.AllOption };
        ArchitectureOptions = new ObservableCollection<string> { DriverFilterCriteria.AllOption, "x64", "ARM64", "x86" };
        SourceOptions = new ObservableCollection<string> { DriverFilterCriteria.AllOption };
        ActivityLogs = new ObservableCollection<ActivityLogEntry>();
        ExtractionCategoryBreakdown = new ObservableCollection<CategoryExtractionSummary>();
        AllBackupPackages = new ObservableCollection<BackupPackageItem>();
        FilteredBackupPackages = new ObservableCollection<BackupPackageItem>();
        BackupCategoryBreakdown = new ObservableCollection<CategoryExtractionSummary>();
        RestoreCompatibilityOptions =
        [
            DriverFilterCriteria.AllOption,
            "Compatible",
            "CompatibleWithWarnings",
            "UnknownCompatibility",
            "Incompatible"
        ];

        CategoryOptions = Enum.GetValues<DriverCategory>();
        ExtractionCategoryOptions = CategoryOptions.Where(c => c != DriverCategory.All).ToArray();
        StatusOptions =
        [
            DriverAnalysisStatus.All,
            DriverAnalysisStatus.Analyzed,
            DriverAnalysisStatus.Extractable,
            DriverAnalysisStatus.FailedAnalysis,
            DriverAnalysisStatus.Skipped
        ];

        RefreshDetectionCommand = new AsyncRelayCommand(RefreshDetectionAsync, () => !IsDetecting && !IsScanning && !IsExtracting && !IsRestoring);
        CancelDetectionCommand = new RelayCommand(CancelDetection, () => IsDetecting);
        BrowseWindowsPathCommand = new AsyncRelayCommand(BrowseWindowsPathAsync, () => !IsDetecting && !IsScanning && !IsExtracting && !IsRestoring);
        BrowseDestinationCommand = new RelayCommand(BrowseDestinationFolder, () => !IsExtracting);
        OpenBackupFolderCommand = new RelayCommand(OpenBackupFolder, () => !string.IsNullOrWhiteSpace(DestinationFolder));

        StartScanCommand = new AsyncRelayCommand(StartScanAsync, CanStartScan);
        StopScanCommand = new RelayCommand(StopScan, () => IsScanning);

        ExtractAllCommand = new AsyncRelayCommand(ExtractAllAsync, () => CanStartExtraction() && AllDrivers.Count > 0);
        ExtractSelectedCommand = new AsyncRelayCommand(ExtractSelectedAsync, () => CanStartExtraction() && SelectedDriversCount > 0);
        ExtractByCategoryCommand = new AsyncRelayCommand(ExtractByCategoryAsync, () => CanStartExtraction() && HasPackagesForExtractionCategory());
        CancelExtractionCommand = new RelayCommand(CancelExtraction, () => IsExtracting);

        BrowseBackupDirectoryCommand = new AsyncRelayCommand(BrowseBackupDirectoryAsync, () => !IsRestoring && !IsLoadingBackup);
        LoadBackupCommand = new AsyncRelayCommand(LoadBackupAsync, () => !IsRestoring && !IsLoadingBackup && !string.IsNullOrWhiteSpace(RestoreBackupPath));
        SelectAllBackupPackagesCommand = new RelayCommand(SelectAllFilteredBackupPackages, () => FilteredBackupPackages.Count > 0);
        DeselectAllBackupPackagesCommand = new RelayCommand(DeselectAllFilteredBackupPackages, () => FilteredBackupPackages.Count > 0);
        ClearRestoreFiltersCommand = new RelayCommand(ClearRestoreFilters);
        RestoreAllCommand = new AsyncRelayCommand(RestoreAllAsync, () => CanStartRestoration() && AllBackupPackages.Count > 0);
        RestoreSelectedCommand = new AsyncRelayCommand(RestoreSelectedAsync, () => CanStartRestoration() && SelectedBackupPackagesCount > 0);
        RestoreByCategoryCommand = new AsyncRelayCommand(RestoreByCategoryAsync, () => CanStartRestoration() && HasBackupPackagesForRestoreCategory());
        CancelRestorationCommand = new RelayCommand(CancelRestoration, () => IsRestoring);

        FilterByStatisticCommand = new RelayCommand(ApplyStatisticFilter);
        SelectAllCommand = new RelayCommand(SelectAllFiltered, () => FilteredDrivers.Count > 0);
        DeselectAllCommand = new RelayCommand(DeselectAllFiltered, () => FilteredDrivers.Count > 0);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        ToggleDetailsCommand = new RelayCommand(() => IsDetailsVisible = !IsDetailsVisible);
        ToggleStatisticsCommand = new RelayCommand(() => IsStatisticsExpanded = !IsStatisticsExpanded);
        ToggleFiltersCommand = new RelayCommand(() => IsFiltersExpanded = !IsFiltersExpanded);
        ToggleActivityLogCommand = new RelayCommand(() => IsActivityLogExpanded = !IsActivityLogExpanded);

        SaveLogCommand = new RelayCommand(SaveActivityLog, () => ActivityLogs.Count > 0);
        CopyLogCommand = new RelayCommand(CopyActivityLog, () => ActivityLogs.Count > 0);
        ClearActivityLogCommand = new RelayCommand(ClearActivityLog, () => ActivityLogs.Count > 0);
    }

    public string Title => "Drivers Management";
    public string Subtitle => "Detect live or offline Windows installations, inspect, back up, and restore verified drivers";

    public DriversWorkspaceTab ActiveWorkspaceTab
    {
        get => _activeWorkspaceTab;
        set
        {
            if (SetProperty(ref _activeWorkspaceTab, value))
            {
                OnPropertyChanged(nameof(IsInspectExtractTabActive));
                OnPropertyChanged(nameof(IsRestoreTabActive));
            }
        }
    }

    public bool IsInspectExtractTabActive => ActiveWorkspaceTab == DriversWorkspaceTab.InspectAndExtract;
    public bool IsRestoreTabActive => ActiveWorkspaceTab == DriversWorkspaceTab.RestoreDrivers;

    // Section A: Windows Target Selection
    public DriverScanMode SelectedScanMode
    {
        get => _selectedScanMode;
        set
        {
            if (SetProperty(ref _selectedScanMode, value))
            {
                OnPropertyChanged(nameof(IsCurrentWindowsMode));
                OnPropertyChanged(nameof(IsOfflineModeSelected));
                HandleTargetChangedIfNeeded();
                NotifySelectedTargetProperties();
                AddActivityLog(
                    ActivityLogLevel.Info,
                    "Target Selection",
                    $"Target mode set to {(value == DriverScanMode.CurrentWindows ? "Current Windows" : "Offline Windows")}.");

                if (value == DriverScanMode.OfflineWindows && !_hasCompletedInitialDetection && !IsDetecting)
                {
                    _ = RefreshDetectionAsync();
                }
            }
        }
    }

    public bool IsCurrentWindowsMode => SelectedScanMode == DriverScanMode.CurrentWindows;
    public bool IsOfflineModeSelected => SelectedScanMode == DriverScanMode.OfflineWindows;

    public bool IsDetecting
    {
        get => _isDetecting;
        private set
        {
            if (SetProperty(ref _isDetecting, value))
            {
                RaiseOperationCommandStates();
            }
        }
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                RaiseOperationCommandStates();
            }
        }
    }

    public bool IsExtracting
    {
        get => _isExtracting;
        private set
        {
            if (SetProperty(ref _isExtracting, value))
            {
                OnPropertyChanged(nameof(IsExtractionProgressVisible));
                RaiseOperationCommandStates();
            }
        }
    }

    public bool IsRestoring
    {
        get => _isRestoring;
        private set
        {
            if (SetProperty(ref _isRestoring, value))
            {
                OnPropertyChanged(nameof(IsRestorationProgressVisible));
                RaiseOperationCommandStates();
            }
        }
    }

    public bool IsLoadingBackup
    {
        get => _isLoadingBackup;
        private set
        {
            if (SetProperty(ref _isLoadingBackup, value))
            {
                RaiseOperationCommandStates();
            }
        }
    }

    public string StartScanButtonText => _hasCompletedScan ? "Refresh Scan" : "Start Scan";

    public ObservableCollection<StoragePartitionItem> AvailablePartitions { get; }
    public ObservableCollection<WindowsInstallationItem> AvailableInstallations { get; }

    public StoragePartitionItem? SelectedPartition
    {
        get => _selectedPartition;
        set
        {
            if (SetProperty(ref _selectedPartition, value) && !_suppressPartitionChangeHandler)
            {
                _ = RefreshInstallationsForSelectedPartitionAsync(value);
            }
        }
    }

    public WindowsInstallationItem? SelectedInstallation
    {
        get => _selectedInstallation;
        set
        {
            if (SetProperty(ref _selectedInstallation, value))
            {
                HandleTargetChangedIfNeeded();
                NotifySelectedTargetProperties();
            }
        }
    }

    public string ManualWindowsPath
    {
        get => _manualWindowsPath;
        set => SetProperty(ref _manualWindowsPath, value);
    }

    public string HostRuntimeModeText => (_currentInstallation?.IsWinPE ?? _environmentInfo.IsWinPE)
        ? "WinPE"
        : _environmentInfo.Mode.ToString();

    public string HostPrivilegeText => _environmentInfo.IsElevated ? "Administrator" : "Standard User";
    public string HostOperatingSystemText => _environmentInfo.OperatingSystemDescription;
    public string HostArchitectureText => _environmentInfo.Architecture;

    public string SelectedWindowsEdition => IsCurrentWindowsMode
        ? (_currentInstallation?.WindowsEdition ?? "Not Detected")
        : (SelectedInstallation?.WindowsEdition ?? "Not Detected");

    public string SelectedWindowsVersion => IsCurrentWindowsMode
        ? (_currentInstallation?.Version ?? "Not Detected")
        : (SelectedInstallation?.Version ?? "Not Detected");

    public string SelectedWindowsBuild => IsCurrentWindowsMode
        ? (_currentInstallation?.Build ?? "Not Detected")
        : (SelectedInstallation?.Build ?? "Not Detected");

    public string SelectedWindowsArchitecture => IsCurrentWindowsMode
        ? (_currentInstallation?.Architecture ?? "Not Detected")
        : (SelectedInstallation?.Architecture ?? "Not Detected");

    public string SelectedWindowsPartition => IsCurrentWindowsMode
        ? (_currentInstallation?.Partition ?? "Not Detected")
        : (SelectedInstallation?.Partition ?? SelectedPartition?.DisplayName ?? "Not Detected");

    public string SelectedWindowsPath => IsCurrentWindowsMode
        ? (_currentInstallation?.WindowsPath ?? "Not Detected")
        : (SelectedInstallation?.WindowsPath ?? "Not Detected");

    public WindowsDetectionConfidence ActiveTargetConfidence
    {
        get
        {
            if (IsCurrentWindowsMode)
            {
                return _currentInstallation?.Confidence ?? WindowsDetectionConfidence.Unavailable;
            }

            if (SelectedInstallation is not null)
            {
                return SelectedInstallation.Confidence;
            }

            if (SelectedPartition is not null && !SelectedPartition.IsAccessible)
            {
                return WindowsDetectionConfidence.Unavailable;
            }

            return WindowsDetectionConfidence.NotAWindowsInstallation;
        }
    }

    public string ActiveTargetConfidenceDisplay => ActiveTargetConfidence switch
    {
        WindowsDetectionConfidence.ValidInstallation => "Valid Windows Installation",
        WindowsDetectionConfidence.PossibleInstallation => "Possible Windows Installation",
        WindowsDetectionConfidence.IncompleteInstallation => "Incomplete Installation",
        WindowsDetectionConfidence.NotAWindowsInstallation => "No Windows Installation",
        WindowsDetectionConfidence.AccessDenied => "Access Denied",
        _ => "Unavailable"
    };

    public string TargetValidationMessage
    {
        get
        {
            if (IsDetecting)
            {
                return "Detecting storage devices and Windows installations...";
            }

            if (IsCurrentWindowsMode)
            {
                return _currentInstallation is not null
                    ? _currentInstallation.ConfidenceReason
                    : (_hasCompletedInitialDetection
                        ? "Live Windows installation details could not be detected on this platform."
                        : "Awaiting Windows detection.");
            }

            if (SelectedInstallation is not null)
            {
                return SelectedInstallation.ConfidenceReason;
            }

            if (SelectedPartition is not null)
            {
                return !SelectedPartition.IsAccessible
                    ? (!string.IsNullOrWhiteSpace(SelectedPartition.AccessibilityNote)
                        ? SelectedPartition.AccessibilityNote
                        : "Selected partition has no accessible filesystem path.")
                    : "No Windows installation detected on the selected partition. Choose another partition or click Browse...";
            }

            return AvailablePartitions.Count == 0 && _hasCompletedInitialDetection
                ? "No storage partitions discovered. Click Refresh or Browse... to select a Windows folder manually."
                : "Select a partition or click Browse... to choose an offline Windows folder.";
        }
    }

    public bool HasTargetValidationMessage => !string.IsNullOrWhiteSpace(TargetValidationMessage);

    public bool HasValidTargetSelected => IsCurrentWindowsMode
        ? (_currentInstallation?.IsUsable ?? false)
        : (SelectedInstallation?.IsUsable ?? false);

    // Section B: Scan Controls
    public double ScanProgress
    {
        get => _scanProgress;
        private set => SetProperty(ref _scanProgress, value);
    }

    public string ElapsedTimeText
    {
        get => _elapsedTimeText;
        private set => SetProperty(ref _elapsedTimeText, value);
    }

    public string ScanStatusText
    {
        get => _scanStatusText;
        private set => SetProperty(ref _scanStatusText, value);
    }

    public string CurrentOperationText
    {
        get => _currentOperationText;
        private set => SetProperty(ref _currentOperationText, value);
    }

    // Section C: Driver Statistics (Clickable Filters)
    public int TotalDriversCount => AllDrivers.Count;
    public int AnalyzedDriversCount => AllDrivers.Count(d => d.Status is DriverAnalysisStatus.Analyzed or DriverAnalysisStatus.Extractable);
    public int ExtractableDriversCount => AllDrivers.Count(d => d.Status == DriverAnalysisStatus.Extractable);
    public int FailedAnalysisCount => AllDrivers.Count(d => d.Status == DriverAnalysisStatus.FailedAnalysis);
    public int SelectedDriversCount => AllDrivers.Count(d => d.IsSelected);
    public int FilteredDriversCount => FilteredDrivers.Count;

    public bool IsTotalFilterActive => SelectedStatus == DriverAnalysisStatus.All;
    public bool IsAnalyzedFilterActive => SelectedStatus == DriverAnalysisStatus.Analyzed;
    public bool IsExtractableFilterActive => SelectedStatus == DriverAnalysisStatus.Extractable;
    public bool IsFailedFilterActive => SelectedStatus == DriverAnalysisStatus.FailedAnalysis;

    // Section D: Search & Filters
    public IReadOnlyList<DriverCategory> CategoryOptions { get; }
    public IReadOnlyList<DriverCategory> ExtractionCategoryOptions { get; }
    public IReadOnlyList<DriverAnalysisStatus> StatusOptions { get; }
    public ObservableCollection<string> ManufacturerOptions { get; }
    public ObservableCollection<string> ArchitectureOptions { get; }
    public ObservableCollection<string> SourceOptions { get; }
    public bool IsSourceFilterEnabled => SourceOptions.Count > 1;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplyFilters();
            }
        }
    }

    public DriverCategory SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetProperty(ref _selectedCategory, value))
            {
                ApplyFilters();
            }
        }
    }

    public string SelectedManufacturer
    {
        get => _selectedManufacturer;
        set
        {
            if (SetProperty(ref _selectedManufacturer, value))
            {
                ApplyFilters();
            }
        }
    }

    public string SelectedArchitecture
    {
        get => _selectedArchitecture;
        set
        {
            if (SetProperty(ref _selectedArchitecture, value))
            {
                ApplyFilters();
            }
        }
    }

    public DriverAnalysisStatus SelectedStatus
    {
        get => _selectedStatus;
        set
        {
            if (SetProperty(ref _selectedStatus, value))
            {
                NotifyStatisticFilterFlags();
                ApplyFilters();
            }
        }
    }

    public string SelectedSource
    {
        get => _selectedSource;
        set
        {
            if (SetProperty(ref _selectedSource, value))
            {
                ApplyFilters();
            }
        }
    }

    // Section E: Drivers DataGrid & Details
    public ObservableCollection<DriverPackageItem> AllDrivers { get; }
    public ObservableCollection<DriverPackageItem> FilteredDrivers { get; }

    public DriverPackageItem? SelectedDriver
    {
        get => _selectedDriver;
        set => SetProperty(ref _selectedDriver, value);
    }

    public bool IsDetailsVisible
    {
        get => _isDetailsVisible;
        set
        {
            if (SetProperty(ref _isDetailsVisible, value))
            {
                OnPropertyChanged(nameof(DetailsToggleButtonText));
            }
        }
    }

    public string DetailsToggleButtonText => IsDetailsVisible ? "Hide Details" : "Show Details";

    public bool IsStatisticsExpanded
    {
        get => _isStatisticsExpanded;
        set => SetProperty(ref _isStatisticsExpanded, value);
    }

    public bool IsFiltersExpanded
    {
        get => _isFiltersExpanded;
        set => SetProperty(ref _isFiltersExpanded, value);
    }

    public bool IsActivityLogExpanded
    {
        get => _isActivityLogExpanded;
        set => SetProperty(ref _isActivityLogExpanded, value);
    }

    public bool IsAllFilteredSelected
    {
        get => FilteredDrivers.Count > 0 && FilteredDrivers.All(d => d.IsSelected);
        set
        {
            if (value)
            {
                SelectAllFiltered();
            }
            else
            {
                DeselectAllFiltered();
            }
        }
    }

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) ||
        SelectedCategory != DriverCategory.All ||
        !string.Equals(SelectedManufacturer, DriverFilterCriteria.AllOption, StringComparison.OrdinalIgnoreCase) ||
        !string.Equals(SelectedArchitecture, DriverFilterCriteria.AllOption, StringComparison.OrdinalIgnoreCase) ||
        SelectedStatus != DriverAnalysisStatus.All ||
        !string.Equals(SelectedSource, DriverFilterCriteria.AllOption, StringComparison.OrdinalIgnoreCase);

    public string EmptyTableTitle => AllDrivers.Count == 0
        ? "No Driver Packages Loaded"
        : "No Matching Driver Packages";

    public string EmptyTableMessage => AllDrivers.Count == 0
        ? "Select a validated Windows target above and click Start Scan to inspect installed driver packages."
        : "No driver packages match the active search or filter criteria. Adjust filters or click Reset.";

    // Section F: Extraction Controls
    public string DestinationFolder
    {
        get => _destinationFolder;
        set
        {
            if (SetProperty(ref _destinationFolder, value))
            {
                OpenBackupFolderCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(BackupStructurePreview));
            }
        }
    }

    public bool PreservePackageStructure
    {
        get => _preservePackageStructure;
        set
        {
            if (SetProperty(ref _preservePackageStructure, value))
            {
                OnPropertyChanged(nameof(BackupStructurePreview));
            }
        }
    }

    public bool VerifyExtractedFiles
    {
        get => _verifyExtractedFiles;
        set => SetProperty(ref _verifyExtractedFiles, value);
    }

    /// <summary>
    /// When false (default) Microsoft inbox packages are excluded from extraction so the backup contains only
    /// third-party drivers.
    /// </summary>
    public bool IncludeInboxDrivers
    {
        get => _includeInboxDrivers;
        set => SetProperty(ref _includeInboxDrivers, value);
    }

    /// <summary>
    /// When true, "Extract All" / "By Category" keep only the newest version of each driver. Packages selected one
    /// by one are never dropped.
    /// </summary>
    public bool KeepLatestVersionOnly
    {
        get => _keepLatestVersionOnly;
        set => SetProperty(ref _keepLatestVersionOnly, value);
    }

    /// <summary>
    /// When true, "Extract All" / "By Category" only extract drivers bound to installed devices of this PC.
    /// Offline Windows cannot be checked, so everything is kept there.
    /// </summary>
    public bool ActiveDriversOnly
    {
        get => _activeDriversOnly;
        set => SetProperty(ref _activeDriversOnly, value);
    }

    public bool OpenFolderOnCompletion
    {
        get => _openFolderOnCompletion;
        set => SetProperty(ref _openFolderOnCompletion, value);
    }

    public DriverCategory SelectedExtractionCategory
    {
        get => _selectedExtractionCategory;
        set
        {
            if (SetProperty(ref _selectedExtractionCategory, value))
            {
                ExtractByCategoryCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public int ExtractionTotalCount
    {
        get => _extractionTotalCount;
        private set => SetProperty(ref _extractionTotalCount, value);
    }

    public int ExtractionProcessedCount
    {
        get => _extractionProcessedCount;
        private set => SetProperty(ref _extractionProcessedCount, value);
    }

    public int ExtractionSucceededCount
    {
        get => _extractionSucceededCount;
        private set => SetProperty(ref _extractionSucceededCount, value);
    }

    public int ExtractionFailedCount
    {
        get => _extractionFailedCount;
        private set => SetProperty(ref _extractionFailedCount, value);
    }

    public int ExtractionSkippedCount
    {
        get => _extractionSkippedCount;
        private set => SetProperty(ref _extractionSkippedCount, value);
    }

    public int ExtractionCategoriesCount
    {
        get => _extractionCategoriesCount;
        private set => SetProperty(ref _extractionCategoriesCount, value);
    }

    public int ExtractionVerifiedCount
    {
        get => _extractionVerifiedCount;
        private set => SetProperty(ref _extractionVerifiedCount, value);
    }

    public int ExtractionIncompleteCount
    {
        get => _extractionIncompleteCount;
        private set => SetProperty(ref _extractionIncompleteCount, value);
    }

    public int ExtractionDuplicatesAvoidedCount
    {
        get => _extractionDuplicatesAvoidedCount;
        private set => SetProperty(ref _extractionDuplicatesAvoidedCount, value);
    }

    public string ExtractionBackupLocationText
    {
        get => _extractionBackupLocationText;
        private set
        {
            if (SetProperty(ref _extractionBackupLocationText, value))
            {
                OnPropertyChanged(nameof(HasExtractionBackupLocation));
            }
        }
    }

    public bool HasExtractionBackupLocation => !string.IsNullOrWhiteSpace(ExtractionBackupLocationText);

    public ObservableCollection<CategoryExtractionSummary> ExtractionCategoryBreakdown { get; }
    public bool HasCategoryBreakdown => ExtractionCategoryBreakdown.Count > 0;

    public bool HasExtractionSummary
    {
        get => _hasExtractionSummary;
        private set
        {
            if (SetProperty(ref _hasExtractionSummary, value))
            {
                OnPropertyChanged(nameof(IsExtractionProgressVisible));
            }
        }
    }

    public bool IsExtractionProgressVisible => IsExtracting || HasExtractionSummary;

    public string ExtractionSummaryText
    {
        get => _extractionSummaryText;
        private set => SetProperty(ref _extractionSummaryText, value);
    }

    public string BackupStructurePreview
    {
        get
        {
            var basePath = string.IsNullOrWhiteSpace(DestinationFolder)
                ? "<Destination>"
                : DestinationFolder.TrimEnd('\\');

            return PreservePackageStructure
                ? $@"{basePath}\<Computer_Model>\<NN - Category>\<Package_Folder>\ (+ Backup_Info\Manifest.json)"
                : $@"{basePath}\<Package_Folder>\";
        }
    }

    // Phase 6: Driver Restoration Properties & Collections
    public ObservableCollection<BackupPackageItem> AllBackupPackages { get; }
    public ObservableCollection<BackupPackageItem> FilteredBackupPackages { get; }
    public ObservableCollection<CategoryExtractionSummary> BackupCategoryBreakdown { get; }
    public IReadOnlyList<string> RestoreCompatibilityOptions { get; }

    public string RestoreBackupPath
    {
        get => _restoreBackupPath;
        set
        {
            if (SetProperty(ref _restoreBackupPath, value))
            {
                LoadBackupCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public BackupPackageItem? SelectedBackupPackage
    {
        get => _selectedBackupPackage;
        set => SetProperty(ref _selectedBackupPackage, value);
    }

    public string RestoreSearchText
    {
        get => _restoreSearchText;
        set
        {
            if (SetProperty(ref _restoreSearchText, value))
            {
                ApplyBackupFilters();
            }
        }
    }

    public DriverCategory RestoreCategoryFilter
    {
        get => _restoreCategoryFilter;
        set
        {
            if (SetProperty(ref _restoreCategoryFilter, value))
            {
                ApplyBackupFilters();
            }
        }
    }

    public string RestoreCompatibilityFilter
    {
        get => _restoreCompatibilityFilter;
        set
        {
            if (SetProperty(ref _restoreCompatibilityFilter, value))
            {
                ApplyBackupFilters();
            }
        }
    }

    public DriverCategory RestoreSelectedCategory
    {
        get => _restoreSelectedCategory;
        set
        {
            if (SetProperty(ref _restoreSelectedCategory, value))
            {
                RestoreByCategoryCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool SkipOlderDriversOnRestore
    {
        get => _skipOlderDriversOnRestore;
        set => SetProperty(ref _skipOlderDriversOnRestore, value);
    }

    public bool SkipUnsignedOnRestore
    {
        get => _skipUnsignedOnRestore;
        set => SetProperty(ref _skipUnsignedOnRestore, value);
    }

    public bool VerifySha256OnRestore
    {
        get => _verifySha256OnRestore;
        set => SetProperty(ref _verifySha256OnRestore, value);
    }

    public bool HasLoadedBackup => _loadedBackupDiscovery is not null;
    public bool HasBackupCategoryBreakdown => BackupCategoryBreakdown.Count > 0;
    public string BackupComputerModelText => _loadedBackupDiscovery?.ComputerModel is { Length: > 0 } m ? m : "Not Loaded";
    public string BackupCreatedDateText => _loadedBackupDiscovery?.GeneratedUtc?.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss") ?? "Unavailable";
    public string BackupSourceWindowsText => _loadedBackupDiscovery is null
        ? "Not Loaded"
        : string.IsNullOrWhiteSpace(_loadedBackupDiscovery.SourceWindowsPath)
            ? "Unknown"
            : $"{_loadedBackupDiscovery.SourceWindowsPath} ({(_loadedBackupDiscovery.IsOnlineSource ? "Online" : "Offline")})";
    public string BackupValidationSummaryText => _loadedBackupDiscovery?.ValidationSummary ?? "Select a backup directory and click Load & Validate Backup.";
    public string BackupValidationBadgeText => _loadedBackupDiscovery?.ValidationStatus switch
    {
        BackupValidationStatus.Valid => "Verified Backup",
        BackupValidationStatus.ValidWithWarnings => "Valid With Warnings",
        BackupValidationStatus.MissingManifestFallback => "Unverified (Missing Manifest)",
        BackupValidationStatus.Invalid => "Invalid Backup",
        _ => "No Backup Loaded"
    };
    public int BackupCategoriesCount => _loadedBackupDiscovery?.CategoriesCount ?? 0;
    public int BackupPackagesCount => _loadedBackupDiscovery?.UniquePackagesCount ?? 0;
    public int BackupVerifiedCount => _loadedBackupDiscovery?.VerifiedPackagesCount ?? 0;
    public int BackupUnverifiedCount => _loadedBackupDiscovery?.IncompleteOrFailedPackagesCount ?? 0;
    public int FilteredBackupPackagesCount => FilteredBackupPackages.Count;
    public int SelectedBackupPackagesCount => AllBackupPackages.Count(p => p.IsSelected);
    public int CompatibleBackupPackagesCount => AllBackupPackages.Count(p => p.CompatibilityStatus == DriverCompatibilityStatus.Compatible);
    public int WarningBackupPackagesCount => AllBackupPackages.Count(p => p.CompatibilityStatus == DriverCompatibilityStatus.CompatibleWithWarnings);
    public int IncompatibleBackupPackagesCount => AllBackupPackages.Count(p => p.CompatibilityStatus == DriverCompatibilityStatus.Incompatible);
    public int UnknownBackupPackagesCount => AllBackupPackages.Count(p => p.CompatibilityStatus == DriverCompatibilityStatus.UnknownCompatibility);
    public bool BackupHasWarnings => _loadedBackupDiscovery is not null && (_loadedBackupDiscovery.Warnings.Count > 0 || _loadedBackupDiscovery.Errors.Count > 0);
    public string BackupWarningsText => _loadedBackupDiscovery is null
        ? string.Empty
        : string.Join(Environment.NewLine, _loadedBackupDiscovery.Errors.Concat(_loadedBackupDiscovery.Warnings).Take(6));

    public bool IsAllFilteredBackupSelected
    {
        get => FilteredBackupPackages.Count > 0 && FilteredBackupPackages.All(p => p.IsSelected);
        set => SetFilteredBackupSelection(value);
    }

    public double RestorationProgress
    {
        get => _restorationProgress;
        private set => SetProperty(ref _restorationProgress, value);
    }

    public string RestorationStatusText
    {
        get => _restorationStatusText;
        private set => SetProperty(ref _restorationStatusText, value);
    }

    public string RestorationSummaryText
    {
        get => _restorationSummaryText;
        private set => SetProperty(ref _restorationSummaryText, value);
    }

    public bool HasRestorationSummary
    {
        get => _hasRestorationSummary;
        private set
        {
            if (SetProperty(ref _hasRestorationSummary, value))
            {
                OnPropertyChanged(nameof(IsRestorationProgressVisible));
            }
        }
    }

    public bool IsRestorationProgressVisible => IsRestoring || HasRestorationSummary;

    public int RestorationTotalCount
    {
        get => _restorationTotalCount;
        private set => SetProperty(ref _restorationTotalCount, value);
    }

    public int RestorationProcessedCount
    {
        get => _restorationProcessedCount;
        private set => SetProperty(ref _restorationProcessedCount, value);
    }

    public int RestorationInstalledCount
    {
        get => _restorationInstalledCount;
        private set => SetProperty(ref _restorationInstalledCount, value);
    }

    public int RestorationAddedOfflineCount
    {
        get => _restorationAddedOfflineCount;
        private set => SetProperty(ref _restorationAddedOfflineCount, value);
    }

    public int RestorationSkippedCount
    {
        get => _restorationSkippedCount;
        private set => SetProperty(ref _restorationSkippedCount, value);
    }

    public int RestorationFailedCount
    {
        get => _restorationFailedCount;
        private set => SetProperty(ref _restorationFailedCount, value);
    }

    public int RestorationAttentionCount
    {
        get => _restorationAttentionCount;
        private set => SetProperty(ref _restorationAttentionCount, value);
    }

    // Section G: Activity Log
    public ObservableCollection<ActivityLogEntry> ActivityLogs { get; }

    // Commands
    public AsyncRelayCommand RefreshDetectionCommand { get; }
    public RelayCommand CancelDetectionCommand { get; }
    public AsyncRelayCommand BrowseWindowsPathCommand { get; }
    public RelayCommand BrowseDestinationCommand { get; }
    public RelayCommand OpenBackupFolderCommand { get; }
    public AsyncRelayCommand StartScanCommand { get; }
    public RelayCommand StopScanCommand { get; }
    public AsyncRelayCommand ExtractAllCommand { get; }
    public AsyncRelayCommand ExtractSelectedCommand { get; }
    public AsyncRelayCommand ExtractByCategoryCommand { get; }
    public RelayCommand CancelExtractionCommand { get; }
    public AsyncRelayCommand BrowseBackupDirectoryCommand { get; }
    public AsyncRelayCommand LoadBackupCommand { get; }
    public RelayCommand SelectAllBackupPackagesCommand { get; }
    public RelayCommand DeselectAllBackupPackagesCommand { get; }
    public RelayCommand ClearRestoreFiltersCommand { get; }
    public AsyncRelayCommand RestoreAllCommand { get; }
    public AsyncRelayCommand RestoreSelectedCommand { get; }
    public AsyncRelayCommand RestoreByCategoryCommand { get; }
    public RelayCommand CancelRestorationCommand { get; }
    public RelayCommand FilterByStatisticCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand DeselectAllCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }
    public RelayCommand ToggleDetailsCommand { get; }
    public RelayCommand ToggleStatisticsCommand { get; }
    public RelayCommand ToggleFiltersCommand { get; }
    public RelayCommand ToggleActivityLogCommand { get; }
    public RelayCommand SaveLogCommand { get; }
    public RelayCommand CopyLogCommand { get; }
    public RelayCommand ClearActivityLogCommand { get; }

    public async Task OnNavigatedToAsync(object? parameter = null, CancellationToken cancellationToken = default)
    {
        _environmentInfo = _environmentInfoService.GetCurrentEnvironment();
        OnPropertyChanged(nameof(HostRuntimeModeText));
        OnPropertyChanged(nameof(HostPrivilegeText));
        OnPropertyChanged(nameof(HostOperatingSystemText));
        OnPropertyChanged(nameof(HostArchitectureText));

        _logger.Information("Navigated to Drivers Management workspace in {Mode} mode.", _environmentInfo.Mode);
        await RefreshDetectionAsync(cancellationToken);
    }

    public Task OnNavigatedFromAsync(CancellationToken cancellationToken = default)
    {
        CancelPendingDetectionOperations();
        CancelActiveDriverScan();
        _extractionCts?.Cancel();
        _restorationCts?.Cancel();
        _logger.Debug("Navigating away from Drivers Management workspace.");
        return Task.CompletedTask;
    }

    public async Task RefreshDetectionAsync(CancellationToken cancellationToken = default)
    {
        CancelPendingDetectionOperations();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _detectionCts = cts;

        IsDetecting = true;
        ScanStatusText = "Detecting Windows...";
        ScanProgress = 0;
        CurrentOperationText = "Discovering storage partitions and Windows installations...";
        NotifySelectedTargetProperties();

        var progress = new Progress<WindowsDetectionProgress>(update =>
        {
            ScanProgress = update.Percentage;
            if (!string.IsNullOrWhiteSpace(update.Message))
            {
                CurrentOperationText = update.Message;
            }
        });

        try
        {
            var result = await _windowsDetectionService.DetectAllAsync(progress, cts.Token);
            if (result.WasCancelled || cts.Token.IsCancellationRequested)
            {
                ScanStatusText = "Detection Cancelled";
                CurrentOperationText = "Windows detection was cancelled.";
                AddActivityLog(ActivityLogLevel.Warning, "Windows Detection", "Detection was cancelled.");
                return;
            }

            _currentInstallation = result.CurrentInstallation is not null
                ? WindowsInstallationItem.FromCore(result.CurrentInstallation)
                : null;

            _allOfflineInstallations = result.OfflineInstallations
                .Select(WindowsInstallationItem.FromCore)
                .ToList();

            AvailablePartitions.Clear();
            foreach (var partition in result.Storage.Partitions)
            {
                AvailablePartitions.Add(StoragePartitionItem.FromCore(partition));
            }

            var preferredPartition = PickPreferredOfflinePartition();
            _suppressPartitionChangeHandler = true;
            try
            {
                SelectedPartition = preferredPartition;
            }
            finally
            {
                _suppressPartitionChangeHandler = false;
            }

            PopulateInstallationsForPartition(preferredPartition, _allOfflineInstallations);

            _hasCompletedInitialDetection = true;
            ScanProgress = 100;
            ScanStatusText = "Detection Complete";
            CurrentOperationText = $"Detected {AvailablePartitions.Count} partition(s), {_allOfflineInstallations.Count} offline Windows candidate(s). Click Start Scan to inspect drivers.";

            OnPropertyChanged(nameof(HostRuntimeModeText));
            NotifySelectedTargetProperties();

            foreach (var warning in result.Warnings)
            {
                AddActivityLog(ActivityLogLevel.Warning, "Storage Discovery", warning);
            }

            foreach (var error in result.Errors)
            {
                AddActivityLog(ActivityLogLevel.Error, "Windows Detection", error);
            }

            AddActivityLog(
                ActivityLogLevel.Info,
                "Windows Detection",
                $"Current OS: {(_currentInstallation?.DisplayName ?? "Not Detected")}. Offline candidates: {_allOfflineInstallations.Count}.");
        }
        catch (OperationCanceledException)
        {
            ScanStatusText = "Detection Cancelled";
            CurrentOperationText = "Windows detection was cancelled.";
            AddActivityLog(ActivityLogLevel.Warning, "Windows Detection", "Detection was cancelled.");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Windows detection failed unexpectedly.");
            ScanStatusText = "Detection Failed";
            CurrentOperationText = $"Windows detection failed: {ex.Message}";
            AddActivityLog(ActivityLogLevel.Error, "Windows Detection", ex.Message);
        }
        finally
        {
            IsDetecting = false;
            if (ReferenceEquals(_detectionCts, cts))
            {
                _detectionCts = null;
            }
            cts.Dispose();
            NotifySelectedTargetProperties();
        }
    }

    private void CancelDetection()
    {
        CancelPendingDetectionOperations();
    }

    private bool CanStartScan() => !IsScanning && !IsDetecting && !IsExtracting && !IsRestoring && HasValidTargetSelected;

    public async Task StartScanAsync(CancellationToken cancellationToken = default)
    {
        if (IsScanning)
        {
            return;
        }

        var target = GetActiveWindowsInstallation();
        if (target is null)
        {
            ScanStatusText = "No Valid Target";
            CurrentOperationText = "Select a valid Current or Offline Windows installation before scanning.";
            AddActivityLog(ActivityLogLevel.Warning, "Driver Scan", CurrentOperationText);
            return;
        }

        CancelActiveDriverScan();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _scanCts = cts;

        IsScanning = true;
        ScanProgress = 0;
        ElapsedTimeText = "00:00:00";
        ScanStatusText = "Scanning Drivers...";
        CurrentOperationText = $"Starting driver scan for {target.SystemInfo.WindowsDirectory}...";

        AddActivityLog(
            ActivityLogLevel.Info,
            "Driver Scan",
            $"Starting {(target.IsCurrentWindows ? "online" : "offline")} driver scan on {target.SystemInfo.WindowsDirectory}.");

        var stopwatch = Stopwatch.StartNew();
        using var timerCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        var timerTask = RunElapsedTimerAsync(stopwatch, timerCts.Token);

        var progress = new Progress<DriverScanProgress>(update =>
        {
            ScanProgress = update.Percentage;
            if (!string.IsNullOrWhiteSpace(update.Message))
            {
                CurrentOperationText = update.Message;
            }
            if (!string.IsNullOrWhiteSpace(update.Stage))
            {
                ScanStatusText = update.DiscoveredCount > 0
                    ? $"{update.Stage} ({update.DiscoveredCount})"
                    : update.Stage;
            }
        });

        try
        {
            var result = await _driverScanningService.ScanDriversAsync(target, progress, cts.Token);

            await timerCts.CancelAsync();
            await timerTask;
            stopwatch.Stop();

            if (result.WasCancelled || cts.Token.IsCancellationRequested)
            {
                ScanProgress = 0;
                ScanStatusText = "Scan Cancelled";
                ElapsedTimeText = result.Elapsed.ToString(@"hh\:mm\:ss");
                CurrentOperationText = "Driver scan was cancelled by user.";
                AddActivityLog(ActivityLogLevel.Warning, "Driver Scan", CurrentOperationText);
                return;
            }

            if (result.TargetInvalid)
            {
                ScanProgress = 0;
                ScanStatusText = "Invalid Target";
                ElapsedTimeText = result.Elapsed.ToString(@"hh\:mm\:ss");
                CurrentOperationText = result.SummaryMessage;
                AddActivityLog(ActivityLogLevel.Warning, "Driver Scan", result.SummaryMessage);
                return;
            }

            LoadPackages(result.Packages.Select(DriverPackageItem.FromCore));
            _hasCompletedScan = true;
            _lastScannedTargetPath = target.SystemInfo.WindowsDirectory;
            OnPropertyChanged(nameof(StartScanButtonText));

            ScanProgress = 100;
            ElapsedTimeText = result.Elapsed.ToString(@"hh\:mm\:ss");
            ScanStatusText = result.Packages.Count == 0
                ? "Completed (0 Drivers)"
                : $"Completed ({result.Packages.Count} Drivers)";
            CurrentOperationText = result.SummaryMessage;

            foreach (var limitation in result.Limitations)
            {
                AddActivityLog(ActivityLogLevel.Info, "Offline Scope", limitation);
            }

            foreach (var issue in result.Issues.Take(25))
            {
                AddActivityLog(
                    issue.IsError ? ActivityLogLevel.Warning : ActivityLogLevel.Info,
                    "Driver Scan Issue",
                    $"{issue.SourcePath}: {issue.Message}");
            }

            if (result.Issues.Count > 25)
            {
                AddActivityLog(
                    ActivityLogLevel.Warning,
                    "Driver Scan Issue",
                    $"Additional {result.Issues.Count - 25} scan issue(s) omitted from Activity Log; check log file for full details.");
            }

            AddActivityLog(
                ActivityLogLevel.Info,
                "Driver Scan",
                $"{result.SummaryMessage} Mode: {(result.IsOnlineTarget ? "Online" : "Offline")}.");
        }
        catch (OperationCanceledException)
        {
            await timerCts.CancelAsync();
            await timerTask;
            ScanProgress = 0;
            ScanStatusText = "Scan Cancelled";
            CurrentOperationText = "Driver scan was cancelled by user.";
            AddActivityLog(ActivityLogLevel.Warning, "Driver Scan", CurrentOperationText);
        }
        catch (Exception ex)
        {
            await timerCts.CancelAsync();
            await timerTask;
            _logger.Error(ex, "Driver scan failed unexpectedly.");
            ScanProgress = 0;
            ScanStatusText = "Scan Failed";
            CurrentOperationText = $"Driver scan failed: {ex.Message}";
            AddActivityLog(ActivityLogLevel.Error, "Driver Scan", ex.Message);
        }
        finally
        {
            IsScanning = false;
            if (ReferenceEquals(_scanCts, cts))
            {
                _scanCts = null;
            }
            cts.Dispose();
        }
    }

    private void StopScan()
    {
        _scanCts?.Cancel();
    }

    private bool CanStartExtraction() => !IsScanning && !IsDetecting && !IsExtracting && !IsRestoring && HasValidTargetSelected;

    private bool HasPackagesForExtractionCategory() =>
        AllDrivers.Any(d => d.Category == SelectedExtractionCategory);

    public Task ExtractAllAsync(CancellationToken cancellationToken = default) =>
        RunExtractionAsync(DriverExtractionMode.All, cancellationToken);

    public Task ExtractSelectedAsync(CancellationToken cancellationToken = default) =>
        RunExtractionAsync(DriverExtractionMode.Selected, cancellationToken);

    public Task ExtractByCategoryAsync(CancellationToken cancellationToken = default) =>
        RunExtractionAsync(DriverExtractionMode.ByCategory, cancellationToken);

    private void CancelExtraction()
    {
        _extractionCts?.Cancel();
    }

    private async Task RunExtractionAsync(DriverExtractionMode mode, CancellationToken cancellationToken)
    {
        if (IsExtracting || IsScanning)
        {
            return;
        }

        var target = GetActiveWindowsInstallation();
        if (target is null)
        {
            ScanStatusText = "No Valid Target";
            CurrentOperationText = "Select a valid Windows installation before extracting drivers.";
            AddActivityLog(ActivityLogLevel.Warning, "Driver Extraction", CurrentOperationText);
            return;
        }

        if (string.IsNullOrWhiteSpace(DestinationFolder))
        {
            CurrentOperationText = "Select a valid destination folder before extracting drivers.";
            AddActivityLog(ActivityLogLevel.Warning, "Driver Extraction", CurrentOperationText);
            return;
        }

        IReadOnlyList<DriverPackageInfo> sourcePackages = mode switch
        {
            DriverExtractionMode.Selected => AllDrivers.Where(d => d.IsSelected).Select(d => d.ToCorePackage()).ToArray(),
            DriverExtractionMode.ByCategory => AllDrivers
                .Where(d => d.Category == SelectedExtractionCategory)
                .Select(d => d.ToCorePackage())
                .ToArray(),
            _ => AllDrivers.Select(d => d.ToCorePackage()).ToArray()
        };

        if (sourcePackages.Count == 0)
        {
            CurrentOperationText = mode switch
            {
                DriverExtractionMode.Selected => "Select one or more driver packages before extracting.",
                DriverExtractionMode.ByCategory => $"No scanned drivers belong to category '{SelectedExtractionCategory}'.",
                _ => "Scan drivers before running extraction."
            };
            AddActivityLog(ActivityLogLevel.Warning, "Driver Extraction", CurrentOperationText);
            return;
        }

        var coreCategory = mode == DriverExtractionMode.ByCategory
            ? DriverPackageItem.MapToCoreCategory(SelectedExtractionCategory)
            : (DriverPackageCategory?)null;

        var initialRequest = new DriverExtractionRequest
        {
            TargetWindows = target,
            Packages = sourcePackages,
            Mode = mode,
            CategoryFilter = coreCategory,
            DestinationRoot = DestinationFolder,
            PreservePackageStructure = PreservePackageStructure,
            VerifyExtractedFiles = VerifyExtractedFiles,
            ExistingBehavior = ExistingDestinationBehavior.FailIfExists,
            ExcludeInboxPackages = !IncludeInboxDrivers,
            KeepLatestVersionOnly = KeepLatestVersionOnly,
            ActiveDriversOnly = ActiveDriversOnly
        };

        var existingConflicts = _driverExtractionService.DetectExistingConflicts(initialRequest);
        var behavior = ExistingDestinationBehavior.FailIfExists;

        if (existingConflicts.Count > 0)
        {
            var choice = _userConfirmationService.ConfirmExistingDestination(
                existingConflicts.Count,
                existingConflicts[0]);

            switch (choice)
            {
                case ExistingDestinationChoice.Overwrite:
                    behavior = ExistingDestinationBehavior.OverwriteExisting;
                    break;
                case ExistingDestinationChoice.SkipExisting:
                    behavior = ExistingDestinationBehavior.SkipExisting;
                    break;
                default:
                    CurrentOperationText = "Extraction cancelled to avoid overwriting existing destination files.";
                    AddActivityLog(ActivityLogLevel.Warning, "Driver Extraction", CurrentOperationText);
                    return;
            }
        }

        var request = initialRequest with { ExistingBehavior = behavior };

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _extractionCts = cts;

        IsExtracting = true;
        HasExtractionSummary = false;
        ExtractionTotalCount = sourcePackages.Count;
        ExtractionProcessedCount = 0;
        ExtractionSucceededCount = 0;
        ExtractionFailedCount = 0;
        ExtractionSkippedCount = 0;
        ExtractionCategoriesCount = 0;
        ExtractionVerifiedCount = 0;
        ExtractionIncompleteCount = 0;
        ExtractionDuplicatesAvoidedCount = 0;
        ExtractionBackupLocationText = string.Empty;
        ExtractionCategoryBreakdown.Clear();
        OnPropertyChanged(nameof(HasCategoryBreakdown));
        ExtractionSummaryText = $"Extracting {sourcePackages.Count} driver package(s)...";
        ScanProgress = 0;
        ElapsedTimeText = "00:00:00";
        ScanStatusText = "Extracting Drivers...";
        CurrentOperationText = $"Extracting {sourcePackages.Count} package(s) to {DestinationFolder}...";

        AddActivityLog(
            ActivityLogLevel.Info,
            "Driver Extraction",
            $"Starting {mode} extraction ({sourcePackages.Count} package(s), {(target.IsCurrentWindows ? "Online" : "Offline")}) -> {DestinationFolder}");

        var stopwatch = Stopwatch.StartNew();
        using var timerCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        var timerTask = RunElapsedTimerAsync(stopwatch, timerCts.Token);

        var progress = new Progress<DriverExtractionProgress>(update =>
        {
            ScanProgress = update.Percentage;
            ExtractionTotalCount = update.TotalCount;
            ExtractionProcessedCount = update.ProcessedCount;
            ExtractionSucceededCount = update.SucceededCount;
            ExtractionFailedCount = update.FailedCount;
            ExtractionSkippedCount = update.SkippedCount;
            if (!string.IsNullOrWhiteSpace(update.Message))
            {
                CurrentOperationText = update.Message;
                ExtractionSummaryText = update.Message;
            }
        });

        try
        {
            var result = await _driverExtractionService.ExtractDriversAsync(request, progress, cts.Token);

            await timerCts.CancelAsync();
            await timerTask;
            stopwatch.Stop();

            ExtractionTotalCount = result.UniquePackagesCount > 0 ? result.UniquePackagesCount : result.TotalRequested;
            ExtractionProcessedCount = result.PackageResults.Count;
            ExtractionSucceededCount = result.SucceededCount;
            ExtractionFailedCount = result.FailedCount;
            ExtractionSkippedCount = result.SkippedCount;
            ExtractionCategoriesCount = result.CategoryCount;
            ExtractionVerifiedCount = result.VerifiedCount;
            ExtractionIncompleteCount = result.IncompleteCount;
            ExtractionDuplicatesAvoidedCount = result.DuplicatePackagesAvoided;
            ExtractionBackupLocationText = !string.IsNullOrWhiteSpace(result.BackupRootPath)
                ? result.BackupRootPath
                : result.DestinationRoot;

            ExtractionCategoryBreakdown.Clear();
            foreach (var catSummary in result.CategoryBreakdown)
            {
                ExtractionCategoryBreakdown.Add(catSummary);
            }
            OnPropertyChanged(nameof(HasCategoryBreakdown));

            ExtractionSummaryText = result.SummaryMessage;
            HasExtractionSummary = true;
            ElapsedTimeText = result.Elapsed.ToString(@"hh\:mm\:ss");

            if (result.WasCancelled || cts.Token.IsCancellationRequested)
            {
                ScanStatusText = "Extraction Cancelled";
                CurrentOperationText = result.SummaryMessage;
                AddActivityLog(ActivityLogLevel.Warning, "Driver Extraction", result.SummaryMessage);
                return;
            }

            ScanProgress = 100;
            ScanStatusText = result.Status switch
            {
                OperationStatus.Success => $"Extracted ({result.SucceededCount})",
                OperationStatus.PartialSuccess => $"Partial ({result.SucceededCount}/{result.TotalRequested})",
                OperationStatus.Skipped => $"Skipped ({result.SkippedCount})",
                _ => "Extraction Failed"
            };
            CurrentOperationText = result.SummaryMessage;

            foreach (var warning in result.Warnings.Take(15))
            {
                AddActivityLog(ActivityLogLevel.Warning, "Extraction Warning", warning);
            }

            foreach (var error in result.Errors.Take(25))
            {
                AddActivityLog(ActivityLogLevel.Error, "Extraction Error", error);
            }

            if (result.Errors.Count > 25)
            {
                AddActivityLog(
                    ActivityLogLevel.Error,
                    "Extraction Error",
                    $"Additional {result.Errors.Count - 25} error(s) omitted; check log file for full details.");
            }

            AddActivityLog(
                result.FailedCount > 0 ? ActivityLogLevel.Warning : ActivityLogLevel.Info,
                "Driver Extraction",
                result.SummaryMessage);

            if (!string.IsNullOrWhiteSpace(result.ManifestPath))
            {
                if (string.IsNullOrWhiteSpace(RestoreBackupPath) && !string.IsNullOrWhiteSpace(result.BackupRootPath))
                {
                    RestoreBackupPath = result.BackupRootPath;
                }

                AddActivityLog(
                    ActivityLogLevel.Info,
                    "Backup Manifest",
                    $"Saved Backup_Info/Manifest.json ({result.UniquePackagesCount} unique package(s), {result.AssociatedDevicesCount} device association(s), {result.DuplicatePackagesAvoided} duplicate(s) avoided).");
            }

            OpenBackupFolderCommand.RaiseCanExecuteChanged();

            if (OpenFolderOnCompletion && result.SucceededCount > 0)
            {
                OpenBackupFolder();
            }
        }
        catch (OperationCanceledException)
        {
            await timerCts.CancelAsync();
            await timerTask;
            ScanStatusText = "Extraction Cancelled";
            CurrentOperationText = "Driver extraction was cancelled by user.";
            ExtractionSummaryText = CurrentOperationText;
            HasExtractionSummary = true;
            AddActivityLog(ActivityLogLevel.Warning, "Driver Extraction", CurrentOperationText);
        }
        catch (Exception ex)
        {
            await timerCts.CancelAsync();
            await timerTask;
            _logger.Error(ex, "Driver extraction failed unexpectedly.");
            ScanProgress = 0;
            ScanStatusText = "Extraction Failed";
            CurrentOperationText = $"Driver extraction failed: {ex.Message}";
            ExtractionSummaryText = CurrentOperationText;
            HasExtractionSummary = true;
            AddActivityLog(ActivityLogLevel.Error, "Driver Extraction", ex.Message);
        }
        finally
        {
            IsExtracting = false;
            if (ReferenceEquals(_extractionCts, cts))
            {
                _extractionCts = null;
            }
            cts.Dispose();
        }
    }

    private async Task RunElapsedTimerAsync(Stopwatch stopwatch, CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                ElapsedTimeText = stopwatch.Elapsed.ToString(@"hh\:mm\:ss");
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when scan finishes or cancels.
        }
    }

    private WindowsInstallation? GetActiveWindowsInstallation()
    {
        var item = IsCurrentWindowsMode ? _currentInstallation : SelectedInstallation;
        if (item is null || !item.IsUsable)
        {
            return null;
        }

        return item.SourceInstallation;
    }

    private void HandleTargetChangedIfNeeded()
    {
        if (_loadedBackupDiscovery is not null)
        {
            RefreshBackupCompatibility();
        }

        if (IsScanning || AllDrivers.Count == 0)
        {
            return;
        }

        var currentTargetPath = SelectedWindowsPath;
        if (string.Equals(_lastScannedTargetPath, currentTargetPath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        ClearPackages();
        _hasCompletedScan = false;
        _lastScannedTargetPath = string.Empty;
        OnPropertyChanged(nameof(StartScanButtonText));
        ScanProgress = 0;
        ElapsedTimeText = "00:00:00";
        ScanStatusText = "Ready";
        CurrentOperationText = "Target changed — click Start Scan to inspect the selected Windows installation.";
    }

    private void CancelActiveDriverScan()
    {
        _scanCts?.Cancel();
    }

    private async Task RefreshInstallationsForSelectedPartitionAsync(StoragePartitionItem? partitionItem)
    {
        _partitionRefreshCts?.Cancel();

        if (partitionItem is null)
        {
            PopulateInstallationsForPartition(null, _allOfflineInstallations);
            NotifySelectedTargetProperties();
            return;
        }

        if (!partitionItem.IsAccessible || partitionItem.SourcePartition is null)
        {
            AvailableInstallations.Clear();
            SelectedInstallation = null;
            NotifySelectedTargetProperties();
            return;
        }

        var cts = new CancellationTokenSource();
        _partitionRefreshCts = cts;

        try
        {
            var detected = await _windowsDetectionService.DetectOfflineWindowsAsync(
                [partitionItem.SourcePartition],
                cancellationToken: cts.Token);

            if (cts.Token.IsCancellationRequested)
            {
                return;
            }

            var items = detected.Select(WindowsInstallationItem.FromCore).ToList();

            _allOfflineInstallations.RemoveAll(existing =>
                string.Equals(existing.SourceInstallation?.PartitionId, partitionItem.Id, StringComparison.OrdinalIgnoreCase));
            _allOfflineInstallations.AddRange(items);

            PopulateInstallationsForPartition(partitionItem, items);
            NotifySelectedTargetProperties();
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer partition selection.
        }
        catch (Exception ex)
        {
            _logger.Warning("Failed refreshing installations for partition {Partition}: {Message}", partitionItem.DisplayName, ex.Message);
            AvailableInstallations.Clear();
            SelectedInstallation = null;
            NotifySelectedTargetProperties();
        }
        finally
        {
            if (ReferenceEquals(_partitionRefreshCts, cts))
            {
                _partitionRefreshCts = null;
            }
            cts.Dispose();
        }
    }

    private async Task BrowseWindowsPathAsync()
    {
        var initialDir = !string.IsNullOrWhiteSpace(ManualWindowsPath) && Directory.Exists(ManualWindowsPath)
            ? ManualWindowsPath
            : null;

        var selectedPath = _folderPickerService.PickFolder(
            "Select Target Windows Folder (e.g. D:\\Windows)",
            initialDir);

        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        await ValidateAndSelectManualFolderAsync(selectedPath);
    }

    /// <summary>
    /// Validates a manually chosen folder path strictly read-only without substituting unrelated folders.
    /// </summary>
    public async Task ValidateAndSelectManualFolderAsync(string selectedPath, CancellationToken cancellationToken = default)
    {
        ManualWindowsPath = selectedPath;
        CurrentOperationText = $"Validating '{selectedPath}'...";

        try
        {
            var validated = await _windowsDetectionService.ValidateManualWindowsFolderAsync(selectedPath, cancellationToken);
            var manualItem = WindowsInstallationItem.FromCore(validated);
            _manualInstallation = manualItem;

            var driveRoot = Path.GetPathRoot(validated.SystemInfo.WindowsDirectory)?.TrimEnd('\\');
            if (!string.IsNullOrWhiteSpace(driveRoot))
            {
                var matchingPartition = AvailablePartitions.FirstOrDefault(p =>
                    string.Equals(p.DriveLetter.TrimEnd('\\'), driveRoot, StringComparison.OrdinalIgnoreCase));

                if (matchingPartition is not null && !ReferenceEquals(matchingPartition, SelectedPartition))
                {
                    _suppressPartitionChangeHandler = true;
                    try
                    {
                        SelectedPartition = matchingPartition;
                    }
                    finally
                    {
                        _suppressPartitionChangeHandler = false;
                    }
                }
            }

            AvailableInstallations.Clear();
            foreach (var offline in _allOfflineInstallations.Where(i =>
                         SelectedPartition is null ||
                         string.Equals(i.SourceInstallation?.PartitionId, SelectedPartition.Id, StringComparison.OrdinalIgnoreCase)))
            {
                AvailableInstallations.Add(offline);
            }

            AvailableInstallations.Add(manualItem);
            SelectedInstallation = manualItem;
            SelectedScanMode = DriverScanMode.OfflineWindows;

            CurrentOperationText = manualItem.IsUsable
                ? $"Validated manual Windows target: {manualItem.WindowsPath}"
                : $"Validation warning for '{selectedPath}': {manualItem.ConfidenceDisplay}";

            var logLevel = manualItem.IsUsable ? ActivityLogLevel.Info : ActivityLogLevel.Warning;
            AddActivityLog(logLevel, "Manual Target", $"{manualItem.ConfidenceDisplay}: {manualItem.ConfidenceReason}");
        }
        catch (OperationCanceledException)
        {
            AddActivityLog(ActivityLogLevel.Warning, "Manual Target", "Manual folder validation was cancelled.");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Manual Windows folder validation failed for {SelectedPath}.", selectedPath);
            AddActivityLog(ActivityLogLevel.Error, "Manual Target", $"Validation failed: {ex.Message}");
        }
        finally
        {
            NotifySelectedTargetProperties();
        }
    }

    public void LoadPackages(IEnumerable<DriverPackageItem> packages)
    {
        ArgumentNullException.ThrowIfNull(packages);

        DetachRowSelectionHandlers();
        AllDrivers.Clear();

        foreach (var package in packages)
        {
            package.PropertyChanged += OnDriverItemPropertyChanged;
            AllDrivers.Add(package);
        }

        RebuildFacetOptions();
        ApplyFilters();
        NotifyStatistics();
        RaiseOperationCommandStates();
    }

    public void ClearPackages()
    {
        DetachRowSelectionHandlers();
        AllDrivers.Clear();
        FilteredDrivers.Clear();
        SelectedDriver = null;

        RebuildFacetOptions();
        NotifyStatistics();
        NotifyEmptyStateProperties();
        SelectAllCommand.RaiseCanExecuteChanged();
        DeselectAllCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(IsAllFilteredSelected));
        RaiseOperationCommandStates();
    }

    public void SelectAllFiltered()
    {
        SetFilteredSelection(true);
        if (FilteredDrivers.Count > 0)
        {
            AddActivityLog(ActivityLogLevel.Info, "Selection", $"Selected {FilteredDrivers.Count} visible package(s).");
        }
    }

    public void DeselectAllFiltered()
    {
        SetFilteredSelection(false);
        if (FilteredDrivers.Count > 0)
        {
            AddActivityLog(ActivityLogLevel.Info, "Selection", "Cleared selection on visible packages.");
        }
    }

    public void ClearFilters()
    {
        _searchText = string.Empty;
        _selectedCategory = DriverCategory.All;
        _selectedManufacturer = DriverFilterCriteria.AllOption;
        _selectedArchitecture = DriverFilterCriteria.AllOption;
        _selectedStatus = DriverAnalysisStatus.All;
        _selectedSource = DriverFilterCriteria.AllOption;

        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(SelectedCategory));
        OnPropertyChanged(nameof(SelectedManufacturer));
        OnPropertyChanged(nameof(SelectedArchitecture));
        OnPropertyChanged(nameof(SelectedStatus));
        OnPropertyChanged(nameof(SelectedSource));
        NotifyStatisticFilterFlags();

        ApplyFilters();
    }

    private void PopulateInstallationsForPartition(
        StoragePartitionItem? partition,
        IReadOnlyList<WindowsInstallationItem> partitionInstallations)
    {
        AvailableInstallations.Clear();

        var relevant = partition is null
            ? _allOfflineInstallations
            : partitionInstallations
                .Where(i => string.Equals(i.SourceInstallation?.PartitionId, partition.Id, StringComparison.OrdinalIgnoreCase) ||
                            string.IsNullOrWhiteSpace(i.SourceInstallation?.PartitionId))
                .ToList();

        foreach (var item in relevant)
        {
            AvailableInstallations.Add(item);
        }

        if (_manualInstallation is not null && !AvailableInstallations.Contains(_manualInstallation))
        {
            AvailableInstallations.Add(_manualInstallation);
        }

        SelectedInstallation = AvailableInstallations.FirstOrDefault(i => i.IsUsable)
            ?? AvailableInstallations.FirstOrDefault();
    }

    private StoragePartitionItem? PickPreferredOfflinePartition()
    {
        var preferredInstallation = _allOfflineInstallations.FirstOrDefault(i => i.IsUsable)
            ?? _allOfflineInstallations.FirstOrDefault();

        if (preferredInstallation?.SourceInstallation is { } source && !string.IsNullOrWhiteSpace(source.PartitionId))
        {
            var matched = AvailablePartitions.FirstOrDefault(p =>
                string.Equals(p.Id, source.PartitionId, StringComparison.OrdinalIgnoreCase));
            if (matched is not null)
            {
                return matched;
            }
        }

        return AvailablePartitions.FirstOrDefault(p => p.IsAccessible)
            ?? AvailablePartitions.FirstOrDefault();
    }

    private void CancelPendingDetectionOperations()
    {
        _detectionCts?.Cancel();
        _partitionRefreshCts?.Cancel();
    }

    private void ApplyStatisticFilter(object? parameter)
    {
        var key = parameter?.ToString();
        var targetStatus = key switch
        {
            "Analyzed" => DriverAnalysisStatus.Analyzed,
            "Extractable" => DriverAnalysisStatus.Extractable,
            "FailedAnalysis" => DriverAnalysisStatus.FailedAnalysis,
            _ => DriverAnalysisStatus.All
        };

        SelectedStatus = targetStatus == DriverAnalysisStatus.All
            ? DriverAnalysisStatus.All
            : (SelectedStatus == targetStatus ? DriverAnalysisStatus.All : targetStatus);
    }

    private void BrowseDestinationFolder()
    {
        var selectedPath = _folderPickerService.PickFolder(
            "Select Backup Destination Folder",
            Directory.Exists(DestinationFolder) ? DestinationFolder : null);

        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        DestinationFolder = selectedPath;
        AddActivityLog(ActivityLogLevel.Info, "Destination", $"Backup destination updated: {selectedPath}");
    }

    private void OpenBackupFolder()
    {
        if (_folderLauncherService.TryOpenFolder(DestinationFolder, out var errorMessage))
        {
            AddActivityLog(ActivityLogLevel.Info, "Destination", $"Opened destination folder: {DestinationFolder}");
        }
        else
        {
            AddActivityLog(ActivityLogLevel.Warning, "Destination", errorMessage ?? "Unable to open destination folder.");
        }
    }

    private void SaveActivityLog()
    {
        if (ActivityLogs.Count == 0)
        {
            return;
        }

        var defaultName = $"ITShopSystemV1-DriversLog-{DateTime.Now:yyyyMMdd-HHmmss}.log";
        var targetFile = _saveFilePickerService.PickSaveFile(
            "Save Drivers Activity Log",
            "Log Files (*.log)|*.log|Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
            defaultName);

        if (string.IsNullOrWhiteSpace(targetFile))
        {
            return;
        }

        try
        {
            var lines = ActivityLogs.Reverse().Select(entry => entry.ToFormattedLine());
            File.WriteAllLines(targetFile, lines);
            AddActivityLog(ActivityLogLevel.Info, "Activity Log", $"Saved activity log to {targetFile}");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to save activity log to {TargetFile}.", targetFile);
            AddActivityLog(ActivityLogLevel.Error, "Activity Log", $"Failed to save log: {ex.Message}");
        }
    }

    private void CopyActivityLog()
    {
        if (ActivityLogs.Count == 0)
        {
            return;
        }

        try
        {
            var content = string.Join(Environment.NewLine, ActivityLogs.Reverse().Select(entry => entry.ToFormattedLine()));
            _clipboardService.SetText(content);
            AddActivityLog(ActivityLogLevel.Info, "Activity Log", "Copied activity log to clipboard.");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to copy activity log to clipboard.");
            AddActivityLog(ActivityLogLevel.Error, "Activity Log", $"Failed to copy log: {ex.Message}");
        }
    }

    private void ClearActivityLog()
    {
        ActivityLogs.Clear();
        NotifyActivityLogCommandStates();
    }

    private void ApplyFilters()
    {
        var criteria = new DriverFilterCriteria
        {
            SearchText = SearchText,
            Category = SelectedCategory,
            Manufacturer = SelectedManufacturer,
            Architecture = SelectedArchitecture,
            Status = SelectedStatus,
            Source = SelectedSource
        };

        var previousSelectedId = SelectedDriver?.Id;

        FilteredDrivers.Clear();
        foreach (var item in AllDrivers)
        {
            if (criteria.Matches(item))
            {
                FilteredDrivers.Add(item);
            }
        }

        SelectedDriver = previousSelectedId is not null
            ? FilteredDrivers.FirstOrDefault(d => d.Id == previousSelectedId)
            : FilteredDrivers.FirstOrDefault();

        OnPropertyChanged(nameof(FilteredDriversCount));
        OnPropertyChanged(nameof(IsAllFilteredSelected));
        NotifyEmptyStateProperties();
        SelectAllCommand.RaiseCanExecuteChanged();
        DeselectAllCommand.RaiseCanExecuteChanged();
    }

    private void RebuildFacetOptions()
    {
        var previousManufacturer = SelectedManufacturer;
        ManufacturerOptions.Clear();
        ManufacturerOptions.Add(DriverFilterCriteria.AllOption);

        foreach (var manufacturer in AllDrivers
            .Select(d => d.Manufacturer)
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase))
        {
            ManufacturerOptions.Add(manufacturer);
        }

        _selectedManufacturer = ManufacturerOptions.Contains(previousManufacturer)
            ? previousManufacturer
            : DriverFilterCriteria.AllOption;
        OnPropertyChanged(nameof(SelectedManufacturer));

        var previousArch = SelectedArchitecture;
        ArchitectureOptions.Clear();
        ArchitectureOptions.Add(DriverFilterCriteria.AllOption);
        foreach (var arch in new[] { "x64", "ARM64", "x86" }
            .Concat(AllDrivers.Select(d => d.Architecture))
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ArchitectureOptions.Add(arch);
        }

        _selectedArchitecture = ArchitectureOptions.Contains(previousArch)
            ? previousArch
            : DriverFilterCriteria.AllOption;
        OnPropertyChanged(nameof(SelectedArchitecture));

        var previousSource = SelectedSource;
        SourceOptions.Clear();
        SourceOptions.Add(DriverFilterCriteria.AllOption);
        foreach (var source in AllDrivers
            .Select(d => d.PackageSource)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
        {
            SourceOptions.Add(source);
        }

        _selectedSource = SourceOptions.Contains(previousSource)
            ? previousSource
            : DriverFilterCriteria.AllOption;
        OnPropertyChanged(nameof(SelectedSource));
        OnPropertyChanged(nameof(IsSourceFilterEnabled));
    }

    private void SetFilteredSelection(bool isSelected)
    {
        _isUpdatingSelectionBatch = true;
        try
        {
            foreach (var item in FilteredDrivers)
            {
                item.IsSelected = isSelected;
            }
        }
        finally
        {
            _isUpdatingSelectionBatch = false;
        }

        OnPropertyChanged(nameof(SelectedDriversCount));
        OnPropertyChanged(nameof(IsAllFilteredSelected));
        ExtractSelectedCommand.RaiseCanExecuteChanged();
    }

    private void OnDriverItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isUpdatingSelectionBatch)
        {
            return;
        }

        if (e.PropertyName == nameof(DriverPackageItem.IsSelected))
        {
            OnPropertyChanged(nameof(SelectedDriversCount));
            OnPropertyChanged(nameof(IsAllFilteredSelected));
            ExtractSelectedCommand.RaiseCanExecuteChanged();
        }
    }

    private void DetachRowSelectionHandlers()
    {
        foreach (var item in AllDrivers)
        {
            item.PropertyChanged -= OnDriverItemPropertyChanged;
        }
    }

    private void NotifyStatistics()
    {
        OnPropertyChanged(nameof(TotalDriversCount));
        OnPropertyChanged(nameof(AnalyzedDriversCount));
        OnPropertyChanged(nameof(ExtractableDriversCount));
        OnPropertyChanged(nameof(FailedAnalysisCount));
        OnPropertyChanged(nameof(SelectedDriversCount));
        OnPropertyChanged(nameof(FilteredDriversCount));
    }

    private void NotifyStatisticFilterFlags()
    {
        OnPropertyChanged(nameof(IsTotalFilterActive));
        OnPropertyChanged(nameof(IsAnalyzedFilterActive));
        OnPropertyChanged(nameof(IsExtractableFilterActive));
        OnPropertyChanged(nameof(IsFailedFilterActive));
    }

    private void NotifySelectedTargetProperties()
    {
        OnPropertyChanged(nameof(SelectedWindowsEdition));
        OnPropertyChanged(nameof(SelectedWindowsVersion));
        OnPropertyChanged(nameof(SelectedWindowsBuild));
        OnPropertyChanged(nameof(SelectedWindowsArchitecture));
        OnPropertyChanged(nameof(SelectedWindowsPartition));
        OnPropertyChanged(nameof(SelectedWindowsPath));
        OnPropertyChanged(nameof(ActiveTargetConfidence));
        OnPropertyChanged(nameof(ActiveTargetConfidenceDisplay));
        OnPropertyChanged(nameof(TargetValidationMessage));
        OnPropertyChanged(nameof(HasTargetValidationMessage));
        OnPropertyChanged(nameof(HasValidTargetSelected));
        RaiseOperationCommandStates();
    }

    private void RaiseOperationCommandStates()
    {
        RefreshDetectionCommand.RaiseCanExecuteChanged();
        CancelDetectionCommand.RaiseCanExecuteChanged();
        BrowseWindowsPathCommand.RaiseCanExecuteChanged();
        BrowseDestinationCommand.RaiseCanExecuteChanged();
        StartScanCommand.RaiseCanExecuteChanged();
        StopScanCommand.RaiseCanExecuteChanged();
        ExtractAllCommand.RaiseCanExecuteChanged();
        ExtractSelectedCommand.RaiseCanExecuteChanged();
        ExtractByCategoryCommand.RaiseCanExecuteChanged();
        CancelExtractionCommand.RaiseCanExecuteChanged();
        BrowseBackupDirectoryCommand.RaiseCanExecuteChanged();
        LoadBackupCommand.RaiseCanExecuteChanged();
        SelectAllBackupPackagesCommand.RaiseCanExecuteChanged();
        DeselectAllBackupPackagesCommand.RaiseCanExecuteChanged();
        RestoreAllCommand.RaiseCanExecuteChanged();
        RestoreSelectedCommand.RaiseCanExecuteChanged();
        RestoreByCategoryCommand.RaiseCanExecuteChanged();
        CancelRestorationCommand.RaiseCanExecuteChanged();
    }

    private void NotifyEmptyStateProperties()
    {
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(EmptyTableTitle));
        OnPropertyChanged(nameof(EmptyTableMessage));
    }

    private void AddActivityLog(ActivityLogLevel level, string operation, string message)
    {
        ActivityLogs.Insert(0, new ActivityLogEntry
        {
            Level = level,
            Operation = operation,
            Message = message
        });

        NotifyActivityLogCommandStates();
    }

    private void NotifyActivityLogCommandStates()
    {
        SaveLogCommand.RaiseCanExecuteChanged();
        CopyLogCommand.RaiseCanExecuteChanged();
        ClearActivityLogCommand.RaiseCanExecuteChanged();
    }

    // =========================================================================
    // Phase 6: Driver Restoration Workflow
    // =========================================================================

    private bool CanStartRestoration() =>
        !IsDetecting &&
        !IsScanning &&
        !IsExtracting &&
        !IsRestoring &&
        !IsLoadingBackup &&
        HasValidTargetSelected &&
        _loadedBackupDiscovery is not null;

    private bool HasBackupPackagesForRestoreCategory()
    {
        var targetCat = DriverPackageItem.MapToCoreCategory(RestoreSelectedCategory);
        return AllBackupPackages.Any(p => p.Category == targetCat ||
            (targetCat == DriverPackageCategory.System && p.Category == DriverPackageCategory.Chipset) ||
            (targetCat == DriverPackageCategory.Other && p.Category is DriverPackageCategory.HID or DriverPackageCategory.Unknown));
    }

    public async Task BrowseBackupDirectoryAsync(CancellationToken cancellationToken = default)
    {
        var initialDir = Directory.Exists(RestoreBackupPath)
            ? RestoreBackupPath
            : (Directory.Exists(DestinationFolder) ? DestinationFolder : null);

        var picked = _folderPickerService.PickFolder("Select Driver Backup Folder", initialDir);
        if (string.IsNullOrWhiteSpace(picked))
        {
            return;
        }

        RestoreBackupPath = picked;
        await LoadBackupAsync(cancellationToken);
    }

    public async Task LoadBackupAsync(CancellationToken cancellationToken = default)
    {
        if (IsLoadingBackup || IsRestoring || string.IsNullOrWhiteSpace(RestoreBackupPath))
        {
            return;
        }

        IsLoadingBackup = true;
        RestorationStatusText = "Validating Backup...";
        HasRestorationSummary = false;

        try
        {
            var discovery = await _driverRestorationService.DiscoverAndValidateBackupAsync(
                RestoreBackupPath,
                VerifySha256OnRestore,
                cancellationToken);

            _loadedBackupDiscovery = discovery;
            if (!string.IsNullOrWhiteSpace(discovery.BackupRootPath))
            {
                _restoreBackupPath = discovery.BackupRootPath;
                OnPropertyChanged(nameof(RestoreBackupPath));
            }

            BackupCategoryBreakdown.Clear();
            foreach (var cat in discovery.Categories)
            {
                BackupCategoryBreakdown.Add(cat);
            }

            RefreshBackupCompatibility();

            NotifyBackupMetadataProperties();
            RestorationStatusText = discovery.ValidationStatus switch
            {
                BackupValidationStatus.Valid => $"Backup Ready ({discovery.VerifiedPackagesCount} verified)",
                BackupValidationStatus.ValidWithWarnings => $"Backup Loaded ({discovery.VerifiedPackagesCount} verified, warnings)",
                BackupValidationStatus.MissingManifestFallback => $"Unverified Fallback ({discovery.UniquePackagesCount} found)",
                _ => "Backup Invalid"
            };

            AddActivityLog(
                discovery.ValidationStatus == BackupValidationStatus.Valid
                    ? ActivityLogLevel.Info
                    : (discovery.ValidationStatus == BackupValidationStatus.Invalid ? ActivityLogLevel.Error : ActivityLogLevel.Warning),
                "Backup Discovery",
                discovery.ValidationSummary);

            foreach (var err in discovery.Errors.Take(10))
            {
                AddActivityLog(ActivityLogLevel.Error, "Backup Validation", err);
            }

            foreach (var warn in discovery.Warnings.Take(10))
            {
                AddActivityLog(ActivityLogLevel.Warning, "Backup Validation", warn);
            }
        }
        catch (OperationCanceledException)
        {
            RestorationStatusText = "Backup Load Cancelled";
            AddActivityLog(ActivityLogLevel.Warning, "Backup Discovery", "Backup validation cancelled.");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to load and validate backup directory '{Path}'.", RestoreBackupPath);
            RestorationStatusText = "Backup Load Failed";
            AddActivityLog(ActivityLogLevel.Error, "Backup Discovery", $"Failed loading backup: {ex.Message}");
        }
        finally
        {
            IsLoadingBackup = false;
            RaiseOperationCommandStates();
        }
    }

    private void RefreshBackupCompatibility()
    {
        DetachBackupSelectionHandlers();
        AllBackupPackages.Clear();

        if (_loadedBackupDiscovery is null)
        {
            FilteredBackupPackages.Clear();
            SelectedBackupPackage = null;
            NotifyBackupMetadataProperties();
            return;
        }

        var target = GetActiveWindowsInstallation();
        if (target is null)
        {
            foreach (var pkg in _loadedBackupDiscovery.Packages)
            {
                var item = new BackupPackageItem { SourcePackage = pkg };
                item.ApplyCompatibility(new DriverCompatibilityEvaluation
                {
                    PackageId = pkg.PackageId,
                    Status = DriverCompatibilityStatus.UnknownCompatibility,
                    IsEligible = pkg.IsValidForRestoration,
                    Summary = "Select a valid Windows target in Section A to evaluate compatibility.",
                    DriverArchitecture = pkg.Architecture
                });
                item.PropertyChanged += OnBackupItemPropertyChanged;
                AllBackupPackages.Add(item);
            }
        }
        else
        {
            var existingCore = string.Equals(_lastScannedTargetPath, target.SystemInfo.WindowsDirectory, StringComparison.OrdinalIgnoreCase)
                ? AllDrivers.Select(d => d.ToCorePackage()).ToArray()
                : null;

            var previews = _driverRestorationService.EvaluateCompatibility(_loadedBackupDiscovery, target, existingCore);
            foreach (var preview in previews)
            {
                var item = BackupPackageItem.FromPreview(preview);
                item.PropertyChanged += OnBackupItemPropertyChanged;
                AllBackupPackages.Add(item);
            }
        }

        ApplyBackupFilters();
        NotifyBackupMetadataProperties();
        RaiseOperationCommandStates();
    }

    private void ApplyBackupFilters()
    {
        var previousId = SelectedBackupPackage?.PackageId;
        FilteredBackupPackages.Clear();

        var search = RestoreSearchText?.Trim() ?? string.Empty;
        var hasSearch = !string.IsNullOrWhiteSpace(search);

        foreach (var item in AllBackupPackages)
        {
            if (RestoreCategoryFilter != DriverCategory.All)
            {
                var filterCat = DriverPackageItem.MapToCoreCategory(RestoreCategoryFilter);
                var matchesCat = item.Category == filterCat ||
                    (filterCat == DriverPackageCategory.System && item.Category == DriverPackageCategory.Chipset) ||
                    (filterCat == DriverPackageCategory.Other && item.Category is DriverPackageCategory.HID or DriverPackageCategory.Unknown);
                if (!matchesCat)
                {
                    continue;
                }
            }

            if (!string.IsNullOrWhiteSpace(RestoreCompatibilityFilter) &&
                !string.Equals(RestoreCompatibilityFilter, DriverFilterCriteria.AllOption, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(item.CompatibilityStatus.ToString(), RestoreCompatibilityFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (hasSearch)
            {
                var matchesText =
                    item.DriverName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    item.OriginalInf.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    item.Provider.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    item.SourcePackage.AssociatedDeviceDescriptions.Any(d => d.Contains(search, StringComparison.OrdinalIgnoreCase)) ||
                    item.SourcePackage.AssociatedHardwareIds.Any(h => h.Contains(search, StringComparison.OrdinalIgnoreCase));
                if (!matchesText)
                {
                    continue;
                }
            }

            FilteredBackupPackages.Add(item);
        }

        SelectedBackupPackage = previousId is not null
            ? FilteredBackupPackages.FirstOrDefault(p => p.PackageId == previousId)
            : FilteredBackupPackages.FirstOrDefault();

        OnPropertyChanged(nameof(FilteredBackupPackagesCount));
        OnPropertyChanged(nameof(IsAllFilteredBackupSelected));
        SelectAllBackupPackagesCommand.RaiseCanExecuteChanged();
        DeselectAllBackupPackagesCommand.RaiseCanExecuteChanged();
    }

    public void SelectAllFilteredBackupPackages()
    {
        SetFilteredBackupSelection(true);
    }

    public void DeselectAllFilteredBackupPackages()
    {
        SetFilteredBackupSelection(false);
    }

    public void ClearRestoreFilters()
    {
        _restoreSearchText = string.Empty;
        _restoreCategoryFilter = DriverCategory.All;
        _restoreCompatibilityFilter = DriverFilterCriteria.AllOption;
        OnPropertyChanged(nameof(RestoreSearchText));
        OnPropertyChanged(nameof(RestoreCategoryFilter));
        OnPropertyChanged(nameof(RestoreCompatibilityFilter));
        ApplyBackupFilters();
    }

    private void SetFilteredBackupSelection(bool isSelected)
    {
        _isUpdatingBackupSelectionBatch = true;
        try
        {
            foreach (var item in FilteredBackupPackages)
            {
                item.IsSelected = isSelected;
            }
        }
        finally
        {
            _isUpdatingBackupSelectionBatch = false;
        }

        OnPropertyChanged(nameof(SelectedBackupPackagesCount));
        OnPropertyChanged(nameof(IsAllFilteredBackupSelected));
        RestoreSelectedCommand.RaiseCanExecuteChanged();
    }

    private void OnBackupItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isUpdatingBackupSelectionBatch)
        {
            return;
        }

        if (e.PropertyName == nameof(BackupPackageItem.IsSelected))
        {
            OnPropertyChanged(nameof(SelectedBackupPackagesCount));
            OnPropertyChanged(nameof(IsAllFilteredBackupSelected));
            RestoreSelectedCommand.RaiseCanExecuteChanged();
        }
    }

    private void DetachBackupSelectionHandlers()
    {
        foreach (var item in AllBackupPackages)
        {
            item.PropertyChanged -= OnBackupItemPropertyChanged;
        }
    }

    public Task RestoreAllAsync(CancellationToken cancellationToken = default) =>
        RunRestorationAsync(DriverRestorationMode.All, cancellationToken);

    public Task RestoreSelectedAsync(CancellationToken cancellationToken = default) =>
        RunRestorationAsync(DriverRestorationMode.Selected, cancellationToken);

    public Task RestoreByCategoryAsync(CancellationToken cancellationToken = default) =>
        RunRestorationAsync(DriverRestorationMode.ByCategory, cancellationToken);

    private void CancelRestoration()
    {
        _restorationCts?.Cancel();
    }

    private async Task RunRestorationAsync(DriverRestorationMode mode, CancellationToken cancellationToken)
    {
        if (IsRestoring || IsLoadingBackup || IsScanning || IsExtracting)
        {
            return;
        }

        var target = GetActiveWindowsInstallation();
        if (target is null)
        {
            RestorationStatusText = "No Valid Target";
            AddActivityLog(ActivityLogLevel.Warning, "Driver Restoration", "Select a valid Windows installation in Section A before restoring.");
            return;
        }

        if (_loadedBackupDiscovery is null || AllBackupPackages.Count == 0)
        {
            RestorationStatusText = "No Backup Loaded";
            AddActivityLog(ActivityLogLevel.Warning, "Driver Restoration", "Load and validate a driver backup before restoring.");
            return;
        }

        var candidateItems = mode switch
        {
            DriverRestorationMode.Selected => AllBackupPackages.Where(p => p.IsSelected).ToArray(),
            DriverRestorationMode.ByCategory => AllBackupPackages.Where(p =>
            {
                var targetCat = DriverPackageItem.MapToCoreCategory(RestoreSelectedCategory);
                return p.Category == targetCat ||
                       (targetCat == DriverPackageCategory.System && p.Category == DriverPackageCategory.Chipset) ||
                       (targetCat == DriverPackageCategory.Other && p.Category is DriverPackageCategory.HID or DriverPackageCategory.Unknown);
            }).ToArray(),
            _ => AllBackupPackages.ToArray()
        };

        if (candidateItems.Length == 0)
        {
            var msg = mode == DriverRestorationMode.Selected
                ? "Select at least one backup package before starting restoration."
                : "No backup packages matched the selected restoration scope.";
            AddActivityLog(ActivityLogLevel.Warning, "Driver Restoration", msg);
            return;
        }

        var incompatibleCount = candidateItems.Count(p => p.CompatibilityStatus == DriverCompatibilityStatus.Incompatible);
        var warningItems = candidateItems
            .SelectMany(p => p.CompatibilityWarnings.Select(w => $"{p.OriginalInf}: {w}"))
            .ToArray();

        var methodDisplay = target.IsCurrentWindows
            ? "PnPUtil (pnputil.exe /add-driver /install)"
            : $"DISM Offline Servicing (/Image:{Directory.GetParent(target.SystemInfo.WindowsDirectory.TrimEnd('\\', '/'))?.FullName} /Add-Driver)";

        var confirmed = _userConfirmationService.ConfirmDriverRestoration(new DriverRestorationConfirmationInfo
        {
            TargetWindowsDisplay = target.DisplayName,
            TargetWindowsPath = target.SystemInfo.WindowsDirectory,
            IsOnlineTarget = target.IsCurrentWindows,
            RestorationMethod = methodDisplay,
            PackageCount = candidateItems.Length,
            WarningCount = warningItems.Length,
            IncompatibleSkippedCount = incompatibleCount,
            SampleWarnings = warningItems.Length > 0 ? string.Join(Environment.NewLine, warningItems.Take(3)) : string.Empty
        });

        if (!confirmed)
        {
            AddActivityLog(ActivityLogLevel.Info, "Driver Restoration", "Driver restoration cancelled at confirmation prompt.");
            return;
        }

        foreach (var item in candidateItems)
        {
            item.RestorationStatus = DriverPackageRestorationStatus.Pending;
            item.RestorationDetail = string.Empty;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _restorationCts = cts;

        IsRestoring = true;
        HasRestorationSummary = false;
        RestorationProgress = 0;
        RestorationStatusText = target.IsCurrentWindows ? "Restoring Drivers..." : "Adding to Offline Image...";
        RestorationTotalCount = candidateItems.Length;
        RestorationProcessedCount = 0;
        RestorationInstalledCount = 0;
        RestorationAddedOfflineCount = 0;
        RestorationSkippedCount = 0;
        RestorationFailedCount = 0;
        RestorationAttentionCount = 0;
        RestorationSummaryText = $"Starting {mode} restoration ({candidateItems.Length} package(s))...";

        AddActivityLog(
            ActivityLogLevel.Info,
            "Driver Restoration",
            $"Starting {mode} restoration -> {target.SystemInfo.WindowsDirectory} ({(target.IsCurrentWindows ? "Online PnPUtil" : "Offline DISM")}).");

        var existingCore = string.Equals(_lastScannedTargetPath, target.SystemInfo.WindowsDirectory, StringComparison.OrdinalIgnoreCase)
            ? AllDrivers.Select(d => d.ToCorePackage()).ToArray()
            : Array.Empty<DriverPackageInfo>();

        var options = new DriverRestorationOptions
        {
            BackupRootPath = _loadedBackupDiscovery.BackupRootPath,
            TargetWindows = target,
            Mode = mode,
            SelectedPackages = candidateItems.Select(i => i.SourcePackage).ToArray(),
            CategoryFilter = mode == DriverRestorationMode.ByCategory
                ? DriverPackageItem.MapToCoreCategory(RestoreSelectedCategory)
                : null,
            ExistingInstalledPackages = existingCore,
            SkipOlderDrivers = SkipOlderDriversOnRestore,
            SkipUnsignedOrInvalid = SkipUnsignedOnRestore,
            RequireSha256Verification = VerifySha256OnRestore
        };

        var progress = new Progress<DriverRestorationProgress>(update =>
        {
            RestorationProgress = update.Percentage;
            RestorationTotalCount = update.TotalCount;
            RestorationProcessedCount = update.ProcessedCount;
            RestorationInstalledCount = update.InstalledCount;
            RestorationAddedOfflineCount = update.AddedOfflineCount;
            RestorationSkippedCount = update.SkippedCount;
            RestorationFailedCount = update.FailedCount;
            RestorationAttentionCount = update.RequiresAttentionCount;
            if (!string.IsNullOrWhiteSpace(update.Message))
            {
                RestorationSummaryText = update.Message;
            }
        });

        try
        {
            var result = await _driverRestorationService.RestoreDriversAsync(options, progress, cts.Token);

            var byId = AllBackupPackages.ToDictionary(p => p.PackageId, StringComparer.OrdinalIgnoreCase);
            foreach (var pkgResult in result.PackageResults)
            {
                if (byId.TryGetValue(pkgResult.PackageId, out var row))
                {
                    row.RestorationStatus = pkgResult.Status;
                    row.RestorationDetail = !string.IsNullOrWhiteSpace(pkgResult.ErrorDetails)
                        ? pkgResult.ErrorDetails
                        : (!string.IsNullOrWhiteSpace(pkgResult.ApiResultText)
                            ? pkgResult.ApiResultText
                            : (pkgResult.Warnings.Count > 0 ? string.Join("; ", pkgResult.Warnings) : pkgResult.RestorationMethod));
                }
            }

            RestorationTotalCount = result.TotalSelected;
            RestorationProcessedCount = result.PackageResults.Count;
            RestorationInstalledCount = result.InstalledCount;
            RestorationAddedOfflineCount = result.AddedToOfflineImageCount;
            RestorationSkippedCount = result.SkippedCount;
            RestorationFailedCount = result.FailedCount;
            RestorationAttentionCount = result.RequiresAttentionCount;
            RestorationSummaryText = result.SummaryMessage;
            HasRestorationSummary = true;

            if (result.WasCancelled || cts.Token.IsCancellationRequested)
            {
                RestorationStatusText = "Restoration Cancelled";
                AddActivityLog(ActivityLogLevel.Warning, "Driver Restoration", result.SummaryMessage);
                return;
            }

            RestorationProgress = 100;
            RestorationStatusText = result.OverallStatus switch
            {
                OperationStatus.Success => target.IsCurrentWindows
                    ? $"Installed ({result.InstalledCount})"
                    : $"Added Offline ({result.AddedToOfflineImageCount})",
                OperationStatus.PartialSuccess => "Partial Success",
                OperationStatus.Skipped => $"Skipped ({result.SkippedCount})",
                _ => "Restoration Failed"
            };

            foreach (var warning in result.Warnings.Take(15))
            {
                AddActivityLog(ActivityLogLevel.Warning, "Restoration Warning", warning);
            }

            foreach (var error in result.Errors.Take(20))
            {
                AddActivityLog(ActivityLogLevel.Error, "Restoration Error", error);
            }

            AddActivityLog(
                result.FailedCount > 0 ? ActivityLogLevel.Warning : ActivityLogLevel.Info,
                "Driver Restoration",
                result.SummaryMessage);
        }
        catch (OperationCanceledException)
        {
            RestorationStatusText = "Restoration Cancelled";
            RestorationSummaryText = "Driver restoration was cancelled by user.";
            HasRestorationSummary = true;
            AddActivityLog(ActivityLogLevel.Warning, "Driver Restoration", RestorationSummaryText);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Driver restoration failed unexpectedly.");
            RestorationProgress = 0;
            RestorationStatusText = "Restoration Failed";
            RestorationSummaryText = $"Driver restoration failed: {ex.Message}";
            HasRestorationSummary = true;
            AddActivityLog(ActivityLogLevel.Error, "Driver Restoration", ex.Message);
        }
        finally
        {
            IsRestoring = false;
            if (ReferenceEquals(_restorationCts, cts))
            {
                _restorationCts = null;
            }
            cts.Dispose();
        }
    }

    private void NotifyBackupMetadataProperties()
    {
        OnPropertyChanged(nameof(HasLoadedBackup));
        OnPropertyChanged(nameof(HasBackupCategoryBreakdown));
        OnPropertyChanged(nameof(BackupComputerModelText));
        OnPropertyChanged(nameof(BackupCreatedDateText));
        OnPropertyChanged(nameof(BackupSourceWindowsText));
        OnPropertyChanged(nameof(BackupValidationSummaryText));
        OnPropertyChanged(nameof(BackupValidationBadgeText));
        OnPropertyChanged(nameof(BackupCategoriesCount));
        OnPropertyChanged(nameof(BackupPackagesCount));
        OnPropertyChanged(nameof(BackupVerifiedCount));
        OnPropertyChanged(nameof(BackupUnverifiedCount));
        OnPropertyChanged(nameof(FilteredBackupPackagesCount));
        OnPropertyChanged(nameof(SelectedBackupPackagesCount));
        OnPropertyChanged(nameof(CompatibleBackupPackagesCount));
        OnPropertyChanged(nameof(WarningBackupPackagesCount));
        OnPropertyChanged(nameof(IncompatibleBackupPackagesCount));
        OnPropertyChanged(nameof(UnknownBackupPackagesCount));
        OnPropertyChanged(nameof(BackupHasWarnings));
        OnPropertyChanged(nameof(BackupWarningsText));
    }

    private static string ResolveDefaultDestinationFolder()
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var baseDir = !string.IsNullOrWhiteSpace(desktop)
            ? desktop
            : AppContext.BaseDirectory;

        return Path.Combine(baseDir, AppConstants.BackupRootFolderName);
    }
}
