namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Metadata describing a self-contained functional module within ITShopSystemV1.
/// </summary>
public sealed record ModuleDescriptor
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string RouteKey { get; init; }
    public string Subtitle { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string IconGlyph { get; init; } = "\uE713";
    public int DisplayOrder { get; init; } = 100;
    public bool SupportsStandaloneWindow { get; init; } = true;
    public bool IsEnabled { get; init; } = true;
    public string Version { get; init; } = "1.0.0";
}
