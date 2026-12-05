using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Modules.Drivers.Models;

/// <summary>
/// UI model describing a detected or manually chosen Windows installation target.
/// </summary>
public sealed record WindowsInstallationItem
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string WindowsEdition { get; init; } = "Not Detected";
    public string Version { get; init; } = "Not Detected";
    public string Build { get; init; } = "Not Detected";
    public string Architecture { get; init; } = "Not Detected";
    public string Partition { get; init; } = "Not Detected";
    public string WindowsPath { get; init; } = "Not Detected";
    public bool IsCurrentWindows { get; init; }
    public bool IsManualSelection { get; init; }
    public WindowsDetectionConfidence Confidence { get; init; } = WindowsDetectionConfidence.Unavailable;
    public string ConfidenceReason { get; init; } = string.Empty;
    public bool IsWinPE { get; init; }
    public WindowsInstallation? SourceInstallation { get; init; }

    public bool IsUsable => Confidence is WindowsDetectionConfidence.ValidInstallation or WindowsDetectionConfidence.PossibleInstallation;

    public string ConfidenceDisplay => Confidence switch
    {
        WindowsDetectionConfidence.ValidInstallation => "Valid Windows Installation",
        WindowsDetectionConfidence.PossibleInstallation => "Possible Windows Installation",
        WindowsDetectionConfidence.IncompleteInstallation => "Incomplete Installation",
        WindowsDetectionConfidence.NotAWindowsInstallation => "Not a Windows Installation",
        WindowsDetectionConfidence.AccessDenied => "Access Denied",
        _ => "Unavailable"
    };

    public override string ToString() => DisplayName;

    public static WindowsInstallationItem FromCore(WindowsInstallation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);

        var edition = FirstValid(
            installation.SystemInfo.ProductName,
            installation.SystemInfo.Edition,
            "Not Detected");

        return new WindowsInstallationItem
        {
            Id = installation.Id,
            DisplayName = installation.DisplayName,
            WindowsEdition = edition,
            Version = FirstValid(installation.SystemInfo.Version, "Not Detected"),
            Build = FirstValid(installation.SystemInfo.BuildNumber, "Not Detected"),
            Architecture = FirstValid(installation.SystemInfo.Architecture, "Not Detected"),
            Partition = FirstValid(installation.PartitionDisplay, installation.SystemInfo.SystemDrive, "Not Detected"),
            WindowsPath = FirstValid(installation.SystemInfo.WindowsDirectory, installation.SystemInfo.InstallationPath, "Not Detected"),
            IsCurrentWindows = installation.IsCurrentWindows,
            IsManualSelection = installation.IsManualSelection,
            Confidence = installation.Confidence,
            ConfidenceReason = installation.ConfidenceReason,
            IsWinPE = installation.SystemInfo.IsWinPE,
            SourceInstallation = installation
        };
    }

    private static string FirstValid(params string[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v) && v != "Unavailable") ?? "Not Detected";
}
