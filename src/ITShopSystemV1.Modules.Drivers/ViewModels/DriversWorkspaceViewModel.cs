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
/// ViewModel driving the Phase 2 Drivers Management UI workspace.
/// Coordinates Windows target selection, UI preview data, search/multi-filter state,
/// DataGrid selection, extraction target settings, and the Activity Log.
/// </summary>
public sealed class DriversWorkspaceViewModel : ObservableObject, INavigableViewModel
{
    private readonly IAppLogger _logger;
    private readonly IEnvironmentInfoService _environmentInfoService;
    private readonly IFolderPickerService _folderPickerService;
    private readonly IFolderLauncherService _folderLauncherService;
    private readonly IDriverPreviewDataProvider _previewDataProvider;

    private EnvironmentInfo? _environmentInfo;
    private DriverScanMode _selectedScanMode = DriverScanMode.CurrentWindows;
    private StoragePartitionItem? _selectedPartition;
    private WindowsInstallationItem? _selectedInstallation;
    private string _manualWindowsPath = string.Empty;

    private double _scanProgress;
    private string _scanStatusText = "Idle — Scan engine scheduled for Phase 4";
    private string _currentOperationText = "Phase 2 UI ready (no real scan active)";

    private string _searchText = string.Empty;
    private DriverCategory _selectedCategory = DriverCategory.All;
    private string _selectedManufacturer = DriverFilterCriteria.AllOption;
    private string _selectedArchitecture = DriverFilterCriteria.AllOption;
    private DriverAnalysisStatus _selectedStatus = DriverAnalysisStatus.All;

    private DriverPackageItem? _selectedDriver;
    private bool _isDetailsVisible = true;
    private bool _isStatisticsExpanded = true;
    private bool _isFiltersExpanded = true;
    private bool _isPreviewDataLoaded;
    private bool _isUpdatingSelectionBatch;
    private string _destinationFolder;

    public DriversWorkspaceViewModel(
        IAppLogger logger,
        IEnvironmentInfoService environmentInfoService,
        IFolderPickerService folderPickerService,
        IFolderLauncherService folderLauncherService,
        IDriverPreviewDataProvider previewDataProvider)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _environmentInfoService = environmentInfoService ?? throw new ArgumentNullException(nameof(environmentInfoService));
        _folderPickerService = folderPickerService ?? throw new ArgumentNullException(nameof(folderPickerService));
        _folderLauncherService = folderLauncherService ?? throw new ArgumentNullException(nameof(folderLauncherService));
        _previewDataProvider = previewDataProvider ?? throw new ArgumentNullException(nameof(previewDataProvider));

        _destinationFolder = ResolveDefaultDestinationFolder();

        AvailablePartitions = new ObservableCollection<StoragePartitionItem>();
        AvailableInstallations = new ObservableCollection<WindowsInstallationItem>();
        AllDrivers = new ObservableCollection<DriverPackageItem>();
        FilteredDrivers = new ObservableCollection<DriverPackageItem>();
        ManufacturerOptions = new ObservableCollection<string> { DriverFilterCriteria.AllOption };
        ArchitectureOptions = new ObservableCollection<string> { DriverFilterCriteria.AllOption, "x64", "ARM64", "x86" };
        ActivityLogs = new ObservableCollection<ActivityLogEntry>();

        CategoryOptions = Enum.GetValues<DriverCategory>();
        StatusOptions = Enum.GetValues<DriverAnalysisStatus>();

        BrowseWindowsPathCommand = new RelayCommand(BrowseWindowsPath);
        BrowseDestinationCommand = new RelayCommand(BrowseDestinationFolder);
        OpenBackupFolderCommand = new RelayCommand(OpenBackupFolder);

        // Engine-dependent commands remain disabled in Phase 2 until Phases 4 & 5.
        StartScanCommand = new RelayCommand(() => { }, () => false);
        StopScanCommand = new RelayCommand(() => { }, () => false);
        ExtractAllCommand = new RelayCommand(() => { }, () => false);
        ExtractSelectedCommand = new RelayCommand(() => { }, () => false);

        SelectAllCommand = new RelayCommand(SelectAllFiltered, () => FilteredDrivers.Count > 0);
        DeselectAllCommand = new RelayCommand(DeselectAllFiltered, () => FilteredDrivers.Count > 0);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        ToggleDetailsCommand = new RelayCommand(() => IsDetailsVisible = !IsDetailsVisible);
        ToggleStatisticsCommand = new RelayCommand(() => IsStatisticsExpanded = !IsStatisticsExpanded);
        ToggleFiltersCommand = new RelayCommand(() => IsFiltersExpanded = !IsFiltersExpanded);
        LoadPreviewDataCommand = new RelayCommand(LoadPreviewData, () => !IsPreviewDataLoaded);
        ClearPreviewDataCommand = new RelayCommand(ClearPreviewData, () => IsPreviewDataLoaded);
        ClearActivityLogCommand = new RelayCommand(() => ActivityLogs.Clear());

        InitializeTargetPlaceholders();
        LoadPreviewData();
    }

    public string Title => "Drivers Management";
    public string Subtitle => "Inspect, filter, and prepare Windows driver backups (Phase 2 UI)";

    public string RuntimeSummary => _environmentInfo is null
        ? "Inspecting host environment..."
        : $"{_environmentInfo.Mode} | {_environmentInfo.OperatingSystemDescription} ({_environmentInfo.Architecture}) | Elevated: {(_environmentInfo.IsElevated ? "Yes" : "No")}";

    // Section A: Windows Selection
    public DriverScanMode SelectedScanMode
    {
        get => _selectedScanMode;
        set
        {
            if (SetProperty(ref _selectedScanMode, value))
            {
                OnPropertyChanged(nameof(IsOfflineModeSelected));
                AddActivityLog(
                    ActivityLogLevel.Info,
                    "Target",
                    $"Target mode switched to {(value == DriverScanMode.CurrentWindows ? "Current Windows" : "Offline Windows")} (detection engine scheduled for Phase 3).");
            }
        }
    }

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
                NotifySelectedInstallationProperties();
            }
        }
    }

    public string ManualWindowsPath
    {
        get => _manualWindowsPath;
        set => SetProperty(ref _manualWindowsPath, value);
    }

    public string SelectedWindowsEdition => SelectedInstallation?.WindowsEdition ?? "Pending Detection (Phase 3)";
    public string SelectedWindowsVersion => SelectedInstallation?.Version ?? "—";
    public string SelectedWindowsBuild => SelectedInstallation?.Build ?? "—";
    public string SelectedWindowsArchitecture => SelectedInstallation?.Architecture ?? "—";
    public string SelectedWindowsPartition => SelectedInstallation?.Partition ?? "—";
    public string SelectedWindowsPath => SelectedInstallation?.WindowsPath ?? "—";

    // Section B: Scan Controls
    public double ScanProgress
    {
        get => _scanProgress;
        private set => SetProperty(ref _scanProgress, value);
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

    // Section C: Driver Statistics
    public int TotalDriversCount => AllDrivers.Count;
    public int AnalyzedDriversCount => AllDrivers.Count(d => d.Status is DriverAnalysisStatus.Analyzed or DriverAnalysisStatus.Extractable);
    public int ExtractableDriversCount => AllDrivers.Count(d => d.Status == DriverAnalysisStatus.Extractable);
    public int FailedAnalysisCount => AllDrivers.Count(d => d.Status == DriverAnalysisStatus.FailedAnalysis);
    public int SelectedDriversCount => AllDrivers.Count(d => d.IsSelected);
    public int FilteredDriversCount => FilteredDrivers.Count;

    // Section D: Search & Filters
    public IReadOnlyList<DriverCategory> CategoryOptions { get; }
    public IReadOnlyList<DriverAnalysisStatus> StatusOptions { get; }
    public ObservableCollection<string> ManufacturerOptions { get; }
    public ObservableCollection<string> ArchitectureOptions { get; }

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
        set => SetProperty(ref _isDetailsVisible, value);
    }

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

    public bool IsPreviewDataLoaded
    {
        get => _isPreviewDataLoaded;
        private set
        {
            if (SetProperty(ref _isPreviewDataLoaded, value))
            {
                LoadPreviewDataCommand.RaiseCanExecuteChanged();
                ClearPreviewDataCommand.RaiseCanExecuteChanged();
            }
        }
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

    // Section F: Extraction Controls
    public string DestinationFolder
    {
        get => _destinationFolder;
        set => SetProperty(ref _destinationFolder, value);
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
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand DeselectAllCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }
    public RelayCommand ToggleDetailsCommand { get; }
    public RelayCommand ToggleStatisticsCommand { get; }
    public RelayCommand ToggleFiltersCommand { get; }
    public RelayCommand LoadPreviewDataCommand { get; }
    public RelayCommand ClearPreviewDataCommand { get; }
    public RelayCommand ClearActivityLogCommand { get; }

    public Task OnNavigatedToAsync(object? parameter = null, CancellationToken cancellationToken = default)
    {
        _environmentInfo = _environmentInfoService.GetCurrentEnvironment();
        OnPropertyChanged(nameof(RuntimeSummary));
        _logger.Information("Navigated to Drivers Management UI in {Mode} mode.", _environmentInfo.Mode);
        return Task.CompletedTask;
    }

    public Task OnNavigatedFromAsync(CancellationToken cancellationToken = default)
    {
        _logger.Debug("Navigating away from Drivers Management UI.");
        return Task.CompletedTask;
    }

    public void SelectAllFiltered()
    {
        SetFilteredSelection(true);
        AddActivityLog(ActivityLogLevel.Info, "Selection", $"Selected {FilteredDrivers.Count} visible row(s).");
    }

    public void DeselectAllFiltered()
    {
        SetFilteredSelection(false);
        AddActivityLog(ActivityLogLevel.Info, "Selection", "Cleared selection on visible rows.");
    }

    public void ClearFilters()
    {
        _searchText = string.Empty;
        _selectedCategory = DriverCategory.All;
        _selectedManufacturer = DriverFilterCriteria.AllOption;
        _selectedArchitecture = DriverFilterCriteria.AllOption;
        _selectedStatus = DriverAnalysisStatus.All;

        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(SelectedCategory));
        OnPropertyChanged(nameof(SelectedManufacturer));
        OnPropertyChanged(nameof(SelectedArchitecture));
        OnPropertyChanged(nameof(SelectedStatus));

        ApplyFilters();
    }

    public void LoadPreviewData()
    {
        DetachRowSelectionHandlers();
        AllDrivers.Clear();

        foreach (var item in _previewDataProvider.GetPreviewDriverPackages())
        {
            item.PropertyChanged += OnDriverItemPropertyChanged;
            AllDrivers.Add(item);
        }

        IsPreviewDataLoaded = true;
        RebuildFacetOptions();
        ApplyFilters();
        SelectedDriver = FilteredDrivers.FirstOrDefault();
        NotifyStatistics();

        AddActivityLog(
            ActivityLogLevel.Warning,
            "UI Preview",
            $"Loaded {AllDrivers.Count} UI preview records (sample layout data only — not detected system drivers).");
    }

    public void ClearPreviewData()
    {
        DetachRowSelectionHandlers();
        AllDrivers.Clear();
        FilteredDrivers.Clear();
        SelectedDriver = null;
        IsPreviewDataLoaded = false;

        RebuildFacetOptions();
        NotifyStatistics();
        SelectAllCommand.RaiseCanExecuteChanged();
        DeselectAllCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(IsAllFilteredSelected));

        AddActivityLog(ActivityLogLevel.Info, "UI Preview", "Cleared UI preview records.");
    }

    private void InitializeTargetPlaceholders()
    {
        AvailablePartitions.Add(new StoragePartitionItem
        {
            Id = "pending-partition",
            DisplayName = "Disk / Partition enumeration pending (Phase 3)",
            IsAccessible = false
        });
        SelectedPartition = AvailablePartitions.FirstOrDefault();

        AvailableInstallations.Add(new WindowsInstallationItem
        {
            Id = "pending-os",
            DisplayName = "Auto-detection scheduled for Phase 3 (or use Browse)",
            WindowsEdition = "Pending Detection (Phase 3)",
            Version = "—",
            Build = "—",
            Architecture = "—",
            Partition = "—",
            WindowsPath = "Use Browse to select a Windows folder"
        });
        SelectedInstallation = AvailableInstallations.FirstOrDefault();

        AddActivityLog(
            ActivityLogLevel.Info,
            "System",
            "Drivers Management UI initialized (Phase 2). Detection (Phase 3), Scanning (Phase 4), and Extraction (Phase 5) engines are pending.");
    }

    private void BrowseWindowsPath()
    {
        var selectedPath = _folderPickerService.PickFolder(
            "Select Target Windows Folder (e.g. C:\\Windows or D:\\Windows)",
            Directory.Exists(ManualWindowsPath) ? ManualWindowsPath : null);

        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        ManualWindowsPath = selectedPath;

        var root = Path.GetPathRoot(selectedPath)?.TrimEnd('\\') ?? "Manual";
        var manualItem = new WindowsInstallationItem
        {
            Id = $"manual-{Guid.NewGuid():N}",
            DisplayName = $"Manual Selection ({selectedPath})",
            WindowsEdition = "Manual Path (Metadata analyzed in Phase 3)",
            Version = "Pending Phase 3",
            Build = "Pending Phase 3",
            Architecture = "Pending Phase 3",
            Partition = root,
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

        AddActivityLog(ActivityLogLevel.Info, "Target", $"Manual Windows path selected: {selectedPath}");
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
        AddActivityLog(ActivityLogLevel.Extraction, "Destination", $"Backup destination updated: {selectedPath}");
    }

    private void OpenBackupFolder()
    {
        if (_folderLauncherService.TryOpenFolder(DestinationFolder, out var errorMessage))
        {
            AddActivityLog(ActivityLogLevel.Success, "Destination", $"Opened destination folder: {DestinationFolder}");
        }
        else
        {
            AddActivityLog(ActivityLogLevel.Warning, "Destination", errorMessage ?? "Unable to open destination folder.");
        }
    }

    private void ApplyFilters()
    {
        var criteria = new DriverFilterCriteria
        {
            SearchText = SearchText,
            Category = SelectedCategory,
            Manufacturer = SelectedManufacturer,
            Architecture = SelectedArchitecture,
            Status = SelectedStatus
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

        if (previousSelectedId is not null)
        {
            SelectedDriver = FilteredDrivers.FirstOrDefault(d => d.Id == previousSelectedId)
                ?? FilteredDrivers.FirstOrDefault();
        }
        else
        {
            SelectedDriver = FilteredDrivers.FirstOrDefault();
        }

        OnPropertyChanged(nameof(FilteredDriversCount));
        OnPropertyChanged(nameof(IsAllFilteredSelected));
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

    private void NotifySelectedInstallationProperties()
    {
        OnPropertyChanged(nameof(SelectedWindowsEdition));
        OnPropertyChanged(nameof(SelectedWindowsVersion));
        OnPropertyChanged(nameof(SelectedWindowsBuild));
        OnPropertyChanged(nameof(SelectedWindowsArchitecture));
        OnPropertyChanged(nameof(SelectedWindowsPartition));
        OnPropertyChanged(nameof(SelectedWindowsPath));
    }

    private void AddActivityLog(ActivityLogLevel level, string category, string message)
    {
        ActivityLogs.Insert(0, new ActivityLogEntry
        {
            Level = level,
            Category = category,
            Message = message
        });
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
