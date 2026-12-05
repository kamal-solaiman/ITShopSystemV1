using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Core.Mvvm;

namespace ITShopSystemV1.Modules.Drivers.Models;

/// <summary>
/// Observable UI row representing a backed-up driver package, its validation/compatibility
/// evaluation against the selected Windows target, and its live Phase 6 restoration status.
/// </summary>
public sealed class BackupPackageItem : ObservableObject
{
    private bool _isSelected;
    private DriverCompatibilityStatus _compatibilityStatus;
    private string _compatibilitySummary = string.Empty;
    private IReadOnlyList<string> _compatibilityWarnings = Array.Empty<string>();
    private IReadOnlyList<string> _compatibilityBlockingReasons = Array.Empty<string>();
    private bool _isEligibleForRestore;
    private DriverPackageRestorationStatus _restorationStatus = DriverPackageRestorationStatus.Pending;
    private string _restorationDetail = string.Empty;

    public required BackupDiscoveryPackage SourcePackage { get; init; }

    public string PackageId => SourcePackage.PackageId;
    public string DriverName => string.IsNullOrWhiteSpace(SourcePackage.DriverName) ? SourcePackage.OriginalInf : SourcePackage.DriverName;
    public string OriginalInf => SourcePackage.OriginalInf;
    public string InfPath => SourcePackage.InfPath;
    public string CategoryFolder => SourcePackage.CategoryFolder;
    public DriverPackageCategory Category => SourcePackage.Category;
    public string CategoryDisplay => string.IsNullOrWhiteSpace(SourcePackage.CategoryFolder) ? SourcePackage.Category.ToString() : SourcePackage.CategoryFolder;
    public string Provider => string.IsNullOrWhiteSpace(SourcePackage.Provider) ? "Unavailable" : SourcePackage.Provider;
    public string Version => string.IsNullOrWhiteSpace(SourcePackage.Version) ? "Unavailable" : SourcePackage.Version;
    public string VersionDisplay => Version;
    public string Architecture => string.IsNullOrWhiteSpace(SourcePackage.Architecture) ? "Unavailable" : SourcePackage.Architecture;
    public string ArchitectureDisplay => Architecture;
    public string DigitalSignature => string.IsNullOrWhiteSpace(SourcePackage.DigitalSignature) ? "Unavailable" : SourcePackage.DigitalSignature;
    public string SignatureDisplay => DigitalSignature;
    public bool IsVerified => SourcePackage.IsVerified;
    public bool IsValidForRestoration => SourcePackage.IsValidForRestoration;
    public string ValidationDisplay => SourcePackage.IsVerified
        ? "Verified (SHA-256)"
        : (SourcePackage.IsValidForRestoration ? "Unverified (Valid INF)" : "Invalid / Incomplete");

    public string DeviceAssociationsDisplay => SourcePackage.AssociatedDeviceDescriptions.Count > 0
        ? string.Join("; ", SourcePackage.AssociatedDeviceDescriptions)
        : (SourcePackage.AssociatedHardwareIds.Count > 0
            ? string.Join("; ", SourcePackage.AssociatedHardwareIds)
            : "None recorded");

    public string DeviceSummary => SourcePackage.AssociatedDeviceDescriptions.Count > 0 || SourcePackage.AssociatedHardwareIds.Count > 0
        ? string.Join(
            Environment.NewLine,
            SourcePackage.AssociatedDeviceDescriptions
                .Concat(SourcePackage.AssociatedHardwareIds)
                .Distinct(StringComparer.OrdinalIgnoreCase))
        : "No devices or Hardware IDs recorded";

    public string HardwareIdsDisplay => SourcePackage.AssociatedHardwareIds.Count > 0
        ? string.Join(Environment.NewLine, SourcePackage.AssociatedHardwareIds)
        : "No Hardware IDs recorded";

    public string ValidationWarningsDisplay => SourcePackage.ValidationErrors.Count > 0
        ? string.Join(Environment.NewLine, SourcePackage.ValidationErrors)
        : (SourcePackage.ValidationWarnings.Count > 0
            ? string.Join(Environment.NewLine, SourcePackage.ValidationWarnings)
            : "No validation issues");

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public DriverCompatibilityStatus CompatibilityStatus
    {
        get => _compatibilityStatus;
        private set
        {
            if (SetProperty(ref _compatibilityStatus, value))
            {
                OnPropertyChanged(nameof(CompatibilityDisplay));
            }
        }
    }

    public string CompatibilityDisplay => CompatibilityStatus switch
    {
        DriverCompatibilityStatus.Compatible => "Compatible",
        DriverCompatibilityStatus.CompatibleWithWarnings => "Compatible (Warnings)",
        DriverCompatibilityStatus.Incompatible => "Incompatible",
        _ => "Unknown"
    };

    public string CompatibilitySummary
    {
        get => _compatibilitySummary;
        private set => SetProperty(ref _compatibilitySummary, value);
    }

    public IReadOnlyList<string> CompatibilityWarnings
    {
        get => _compatibilityWarnings;
        private set
        {
            if (SetProperty(ref _compatibilityWarnings, value))
            {
                OnPropertyChanged(nameof(CompatibilityDetailsDisplay));
                OnPropertyChanged(nameof(HasCompatibilityWarnings));
                OnPropertyChanged(nameof(CompatibilityWarningsText));
            }
        }
    }

    public bool HasCompatibilityWarnings => CompatibilityWarnings.Count > 0 || CompatibilityBlockingReasons.Count > 0;

    public string CompatibilityWarningsText => string.Join(
        Environment.NewLine,
        CompatibilityBlockingReasons.Concat(CompatibilityWarnings));

    public IReadOnlyList<string> CompatibilityBlockingReasons
    {
        get => _compatibilityBlockingReasons;
        private set
        {
            if (SetProperty(ref _compatibilityBlockingReasons, value))
            {
                OnPropertyChanged(nameof(CompatibilityDetailsDisplay));
                OnPropertyChanged(nameof(HasCompatibilityWarnings));
                OnPropertyChanged(nameof(CompatibilityWarningsText));
            }
        }
    }

    public bool IsEligibleForRestore
    {
        get => _isEligibleForRestore;
        private set => SetProperty(ref _isEligibleForRestore, value);
    }

    public string CompatibilityDetailsDisplay
    {
        get
        {
            var lines = CompatibilityBlockingReasons
                .Concat(CompatibilityWarnings)
                .ToArray();
            return lines.Length > 0 ? string.Join(Environment.NewLine, lines) : CompatibilitySummary;
        }
    }

    public DriverPackageRestorationStatus RestorationStatus
    {
        get => _restorationStatus;
        set
        {
            if (SetProperty(ref _restorationStatus, value))
            {
                OnPropertyChanged(nameof(RestorationStatusDisplay));
            }
        }
    }

    public string RestorationStatusDisplay => RestorationStatus switch
    {
        DriverPackageRestorationStatus.Pending => "Pending",
        DriverPackageRestorationStatus.Validating => "Validating...",
        DriverPackageRestorationStatus.Installing => "Installing...",
        DriverPackageRestorationStatus.Installed => "Installed",
        DriverPackageRestorationStatus.AddedToOfflineImage => "Added (Offline)",
        DriverPackageRestorationStatus.Skipped => "Skipped",
        DriverPackageRestorationStatus.Failed => "Failed",
        DriverPackageRestorationStatus.Cancelled => "Cancelled",
        DriverPackageRestorationStatus.RequiresAttention => "Attention",
        _ => RestorationStatus.ToString()
    };

    public string RestorationDetail
    {
        get => _restorationDetail;
        set
        {
            if (SetProperty(ref _restorationDetail, value))
            {
                OnPropertyChanged(nameof(HasRestorationDetail));
            }
        }
    }

    public bool HasRestorationDetail => !string.IsNullOrWhiteSpace(RestorationDetail);

    public void ApplyCompatibility(DriverCompatibilityEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(evaluation);

        CompatibilityStatus = evaluation.Status;
        CompatibilitySummary = evaluation.Summary;
        CompatibilityWarnings = evaluation.Warnings;
        CompatibilityBlockingReasons = evaluation.BlockingReasons;
        IsEligibleForRestore = evaluation.IsEligible;
    }

    public static BackupPackageItem FromPreview(DriverRestorationPackagePreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);

        var item = new BackupPackageItem
        {
            SourcePackage = preview.Package
        };
        item.ApplyCompatibility(preview.Compatibility);
        return item;
    }
}
