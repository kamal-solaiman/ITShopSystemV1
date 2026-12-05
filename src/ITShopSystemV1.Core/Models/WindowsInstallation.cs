using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Represents a validated or candidate Windows installation (live, offline, or manually browsed).
/// </summary>
public sealed record WindowsInstallation
{
    public required string Id { get; init; }
    public bool IsCurrentWindows { get; init; }
    public bool IsManualSelection { get; init; }
    public WindowsDetectionConfidence Confidence { get; init; }
    public string ConfidenceReason { get; init; } = string.Empty;
    public int? DiskNumber { get; init; }
    public int? PartitionNumber { get; init; }
    public string PartitionId { get; init; } = string.Empty;
    public string PartitionDisplay { get; init; } = "Unavailable";
    public string VolumeGuidPath { get; init; } = string.Empty;
    public required WindowsSystemInformation SystemInfo { get; init; }

    public bool HasSystem32Directory { get; init; }
    public bool HasConfigDirectory { get; init; }
    public bool HasSystemHive { get; init; }
    public bool HasSoftwareHive { get; init; }
    public bool HasDriverStore { get; init; }
    public bool HasInfDirectory { get; init; }
    public bool HasKernelBinary { get; init; }

    public DateTimeOffset DetectedAt { get; init; } = DateTimeOffset.Now;

    public bool IsUsable => Confidence is WindowsDetectionConfidence.ValidInstallation or WindowsDetectionConfidence.PossibleInstallation;

    public string DisplayName => BuildDisplayName();

    public override string ToString() => DisplayName;

    private string BuildDisplayName()
    {
        var namePart = !string.IsNullOrWhiteSpace(SystemInfo.ProductName) && SystemInfo.ProductName != "Unavailable"
            ? SystemInfo.ProductName
            : (!string.IsNullOrWhiteSpace(SystemInfo.Edition) && SystemInfo.Edition != "Unavailable"
                ? SystemInfo.Edition
                : "Windows Installation");

        var buildPart = !string.IsNullOrWhiteSpace(SystemInfo.BuildNumber) && SystemInfo.BuildNumber != "Unavailable"
            ? $"Build {SystemInfo.BuildNumber}"
            : "Build Unavailable";

        var archPart = !string.IsNullOrWhiteSpace(SystemInfo.Architecture) && SystemInfo.Architecture != "Unavailable"
            ? SystemInfo.Architecture
            : "Unknown Arch";

        var scopeTag = IsCurrentWindows
            ? " [Current OS]"
            : (IsManualSelection ? " [Manual]" : string.Empty);

        var confidenceSuffix = Confidence == WindowsDetectionConfidence.ValidInstallation
            ? string.Empty
            : $" ({Confidence})";

        return $"{namePart} — {buildPart} — {archPart}{scopeTag}{confidenceSuffix}";
    }
}
