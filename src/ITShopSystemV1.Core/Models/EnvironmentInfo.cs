using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Captures host execution context details for diagnostics and WinPE compatibility handling.
/// </summary>
public sealed record EnvironmentInfo
{
    public required RuntimeEnvironmentMode Mode { get; init; }
    public required string OperatingSystemDescription { get; init; }
    public required string Architecture { get; init; }
    public required bool IsElevated { get; init; }
    public required string DotNetVersion { get; init; }
    public required string ApplicationVersion { get; init; }
    public required string LogDirectory { get; init; }
    public required string MachineName { get; init; }

    public bool IsWinPE => Mode == RuntimeEnvironmentMode.WinPE;
}
