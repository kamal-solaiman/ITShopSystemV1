namespace ITShopSystemV1.Core.Enums;

/// <summary>
/// Represents the classification confidence for a candidate live, offline, or manual Windows installation.
/// </summary>
public enum WindowsDetectionConfidence
{
    ValidInstallation = 0,
    PossibleInstallation = 1,
    IncompleteInstallation = 2,
    NotAWindowsInstallation = 3,
    AccessDenied = 4,
    Unavailable = 5
}
