namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Metadata parsed read-only from a Windows .inf driver setup file.
/// </summary>
public sealed record ParsedInfMetadata
{
    public bool ParsedSuccessfully { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public string InfPath { get; init; } = string.Empty;
    public string InfFileName { get; init; } = string.Empty;
    public string DriverName { get; init; } = string.Empty;
    public string ProviderName { get; init; } = string.Empty;
    public string ManufacturerName { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Date { get; init; } = string.Empty;
    public string DriverClass { get; init; } = string.Empty;
    public string ClassGuid { get; init; } = string.Empty;
    public string CatalogFile { get; init; } = string.Empty;
    public string ArchitectureHint { get; init; } = string.Empty;
    public IReadOnlyList<string> SupportedArchitectures { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> HardwareIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> DeviceDescriptions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ReferencedFiles { get; init; } = Array.Empty<string>();
    public bool HasWindowsNtSignature { get; init; }
}

/// <summary>
/// Strictly read-only parser for Windows INF driver files.
/// </summary>
public interface IInfParser
{
    ParsedInfMetadata Parse(string infPath, CancellationToken cancellationToken = default);
}
