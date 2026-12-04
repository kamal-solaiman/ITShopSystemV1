using ITShopSystemV1.Core.Mvvm;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Represents an entry in the application navigation shell.
/// </summary>
public sealed class NavigationItem : ObservableObject
{
    private bool _isSelected;

    public required string RouteKey { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; init; } = string.Empty;
    public string IconGlyph { get; init; } = "\uE80F";
    public int DisplayOrder { get; init; }
    public bool SupportsStandaloneWindow { get; init; }
    public bool IsModuleEntry { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
