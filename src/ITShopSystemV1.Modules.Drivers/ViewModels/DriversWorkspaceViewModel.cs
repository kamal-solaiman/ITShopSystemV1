using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using ITShopSystemV1.Core.Common;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Core.Mvvm;
using ITShopSystemV1.Modules.Drivers.Commands;
using ITShopSystemV1.Modules.Drivers.Interfaces;
using ITShopSystemV1.Modules.Drivers.Models;

namespace ITShopSystemV1.Modules.Drivers.ViewModels;

/// <summary>
/// ViewModel driving the refined Drivers Management workspace.
/// Coordinates target selection, scan status, clickable statistics, multi-facet filtering,
/// package selection, details inspection, extraction options, and the collapsible Activity Log.
/// </summary>
public sealed class DriversWorkspaceViewModel : ObservableObject, INavigableViewModel
{
    private readonly IAppLogger _logger;
    private readonly IEnvironmentInfoService _environmentInfoService;
    private readonly IFolderPickerService _folderPickerService;
    private readonly IFolderLauncherService _folderLauncherService;
    private readonly ISaveFilePickerService _saveFilePickerService;
    private readonly IClipboardService _clipboardService;

    private EnvironmentInfo _environmentInfo;
    private DriverScanMode _selectedScanMode = DriverScanMode.CurrentWindows;
    private StoragePartitionItem? _selectedPartition;
    private WindowsInstallationItem? _selectedInstallation;
    private string _manualWindowsPath = string.Empty;

    private double _scanProgress;
    private string _elapsedTimeText = "00:00:00";
    private string _scanStatusText = "Not Started";
    private string _currentOperationText = "Scanning engine scheduled for Phase 4";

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

    public DriversWorkspaceViewModel(
        IAppLogger logger,
        IEnvironmentInfoService environmentInfoService,
        IFolderPickerService folderPickerService,
        IFolderLauncherService folderLauncherService,
        ISaveFilePickerService saveFilePickerService,
        IClipboardService clipboardService)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _environmentInfoService = environmentInfoService ?? throw new ArgumentNullException(nameof(environmentInfoService));
        _folderPickerService = folderPickerService ?? throw new ArgumentNullException(nameof(folderPickerService));
        _folderLauncherService = folderLauncherService ?? throw new ArgumentNullException(nameof(folderLauncherService));
        _saveFilePickerService = saveFilePickerService ?? throw new ArgumentNullException(nameof(saveFilePickerService));
        _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));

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

        CategoryOptions = Enum.GetValues<DriverCategory>();
        StatusOptions =
        [
            DriverAnalysisStatus.All,
            DriverAnalysisStatus.Analyzed,
            DriverAnalysisStatus.Extractable,
            DriverAnalysisStatus.FailedAnalysis,
            DriverAnalysisStatus.Skipped
        ];

        BrowseWindowsPathCommand = new RelayCommand(BrowseWindowsPath);
        BrowseDestinationCommand = new RelayCommand(BrowseDestinationFolder);
        OpenBackupFolderCommand = new RelayCommand(OpenBackupFolder, () => !string.IsNullOrWhiteSpace(DestinationFolder));

        // Engine-dependent actions remain disabled until Phases 4 & 5.
        StartScanCommand = new RelayCommand(() => { }, () => false);
        StopScanCommand = new RelayCommand(() => { }, () => false);
        ExtractAllCommand = new RelayCommand(() => { }, () => false);
        ExtractSelectedCommand = new RelayCommand(() => { }, () => false);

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

        InitializeOfflinePlaceholders();
    }

    public string Title => "Drivers Management";
    public string Subtitle => "Inspect, filter, and prepare Windows driver package backups";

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
                NotifySelectedTargetProperties();
                AddActivityLog(
                    ActivityLogLevel.Info,
                    "Target Selection",
                    $"Target mode set to {(value == DriverScanMode.CurrentWindows ? "Current Windows" : "Offline Windows")}.");
            }
        }
    }

    public bool IsCurrentWindowsMode => SelectedScanMode == DriverScanMode.CurrentWindows;
    public bool IsOfflineModeSelected => SelectedScanMode == DriverScanMode.OfflineWindows;

    public ObservableCollection<StoragePartitionItem> AvailablePartitions { get; }
    public ObservableCollection<WindowsInstallationItem> AvailableInstallations { get; }

    public StoragePartitionItem? SelectedPartition
    {
        get => _selectedPartition;
        set => SetProperty(ref _selectedPartition, value);
    }

    public WindowsInstallationItem? SelectedInstallation
    {
        get => _selectedInstallation;
        set
        {
            if (SetProperty(ref _selectedInstallation, value))
            {
                NotifySelectedTargetProperties();
            }
        }
    }

    public string ManualWindowsPath
    {
        get => _manualWindowsPath;
        set => SetProperty(ref _manualWindowsPath, value);
    }

    public string HostRuntimeModeText => _environmentInfo.IsWinPE ? "WinPE" : _environmentInfo.Mode.ToString();
    public string HostPrivilegeText => _environmentInfo.IsElevated ? "Administrator" : "Standard User";
    public string HostOperatingSystemText => _environmentInfo.OperatingSystemDescription;
    public string HostArchitectureText => _environmentInfo.Architecture;

    public string SelectedWindowsEdition => IsCurrentWindowsMode
        ? _environmentInfo.OperatingSystemDescription
        : (SelectedInstallation?.WindowsEdition ?? "Pending Detection");

    public string SelectedWindowsVersion => IsCurrentWindowsMode
        ? "Pending Detection"
        : (SelectedInstallation?.Version ?? "Not Detected");

    public string SelectedWindowsBuild => IsCurrentWindowsMode
        ? "Pending Detection"
        : (SelectedInstallation?.Build ?? "Not Detected");

    public string SelectedWindowsArchitecture => IsCurrentWindowsMode
        ? _environmentInfo.Architecture
        : (SelectedInstallation?.Architecture ?? "Not Detected");

    public string SelectedWindowsPartition
    {
        get
        {
            if (!IsCurrentWindowsMode)
            {
                return SelectedInstallation?.Partition ?? "Not Detected";
            }

            var currentPath = ResolveCurrentWindowsDirectory();
            var root = Path.GetPathRoot(currentPath)?.TrimEnd('\\');
            return string.IsNullOrWhiteSpace(root) ? "Not Detected" : root;
        }
    }

    public string SelectedWindowsPath => IsCurrentWindowsMode
        ? ResolveCurrentWindowsDirectory()
        : (SelectedInstallation?.WindowsPath ?? "Not Detected");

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
        ? "Driver discovery and INF scanning will be enabled in Phase 4. Select a Windows target above to prepare your workspace."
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

    public string BackupStructurePreview
    {
        get
        {
            var basePath = string.IsNullOrWhiteSpace(DestinationFolder)
                ? "<Destination>"
                : DestinationFolder.TrimEnd('\\');

            return PreservePackageStructure
                ? $@"{basePath}\<Manufacturer>\<Category>\<Package_Folder>\"
                : $@"{basePath}\<Package_Folder>\";
        }
    }

    // Section G: Activity Log
    public ObservableCollection<ActivityLogEntry> ActivityLogs { get; }

    // Commands
    public RelayCommand BrowseWindowsPathCommand { get; }
    public RelayCommand BrowseDestinationCommand { get; }
    public RelayCommand OpenBackupFolderCommand { get; }
    public RelayCommand StartScanCommand { get; }
    public RelayCommand StopScanCommand { get; }
    public RelayCommand ExtractAllCommand { get; }
    public RelayCommand ExtractSelectedCommand { get; }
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

    public Task OnNavigatedToAsync(object? parameter = null, CancellationToken cancellationToken = default)
    {
        _environmentInfo = _environmentInfoService.GetCurrentEnvironment();
        OnPropertyChanged(nameof(HostRuntimeModeText));
        OnPropertyChanged(nameof(HostPrivilegeText));
        OnPropertyChanged(nameof(HostOperatingSystemText));
        OnPropertyChanged(nameof(HostArchitectureText));
        NotifySelectedTargetProperties();

        _logger.Information("Navigated to Drivers Management workspace in {Mode} mode.", _environmentInfo.Mode);
        return Task.CompletedTask;
    }

    public Task OnNavigatedFromAsync(CancellationToken cancellationToken = default)
    {
        _logger.Debug("Navigating away from Drivers Management workspace.");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Populates the driver packages collection from an engine result or explicit UI test fixture.
    /// </summary>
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

    private void InitializeOfflinePlaceholders()
    {
        AvailablePartitions.Add(new StoragePartitionItem
        {
            Id = "pending-partition",
            DisplayName = "Pending Detection (Phase 3)",
            IsAccessible = false
        });
        SelectedPartition = AvailablePartitions.FirstOrDefault();

        AvailableInstallations.Add(new WindowsInstallationItem
        {
            Id = "pending-os",
            DisplayName = "Pending Detection — Use Browse to select manually",
            WindowsEdition = "Pending Detection",
            Version = "Not Detected",
            Build = "Not Detected",
            Architecture = "Not Detected",
            Partition = "Not Detected",
            WindowsPath = "Not Detected"
        });
        SelectedInstallation = AvailableInstallations.FirstOrDefault();
    }

    private void BrowseWindowsPath()
    {
        var selectedPath = _folderPickerService.PickFolder(
            "Select Target Windows Folder (e.g. D:\\Windows)",
            Directory.Exists(ManualWindowsPath) ? ManualWindowsPath : null);

        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        ManualWindowsPath = selectedPath;

        var root = Path.GetPathRoot(selectedPath)?.TrimEnd('\\');
        var manualItem = new WindowsInstallationItem
        {
            Id = $"manual-{Guid.NewGuid():N}",
            DisplayName = $"Manual Folder — {selectedPath}",
            WindowsEdition = "Pending Detection",
            Version = "Not Detected",
            Build = "Not Detected",
            Architecture = "Not Detected",
            Partition = string.IsNullOrWhiteSpace(root) ? "Not Detected" : root,
            WindowsPath = selectedPath,
            IsManualSelection = true
        };

        var existingManual = AvailableInstallations.FirstOrDefault(i => i.IsManualSelection);
        if (existingManual is not null)
        {
            AvailableInstallations.Remove(existingManual);
        }

        AvailableInstallations.Add(manualItem);
        SelectedInstallation = manualItem;
        SelectedScanMode = DriverScanMode.OfflineWindows;

        AddActivityLog(ActivityLogLevel.Info, "Target Selection", $"Manual Windows path selected: {selectedPath}");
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

    private static string ResolveCurrentWindowsDirectory()
    {
        if (!OperatingSystem.IsWindows())
        {
            return "Not Detected";
        }

        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return string.IsNullOrWhiteSpace(winDir) ? "Not Detected" : winDir;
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
