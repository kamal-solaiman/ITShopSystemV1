namespace ITShopSystemV1.Modules.Drivers.Models;

/// <summary>
/// Analysis / extraction readiness status of a driver package entry.
/// </summary>
public enum DriverAnalysisStatus
{
    All = 0,
    Analyzed = 1,
    Extractable = 2,
    FailedAnalysis = 3,
    Skipped = 4,
    PreviewSample = 5
}
