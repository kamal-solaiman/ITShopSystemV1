using System.Windows;

namespace ITShopSystemV1.Modules.Drivers.Converters;

/// <summary>
/// Freezable proxy allowing detached XAML trees (such as DataGrid column headers)
/// to bind cleanly without WPF binding errors.
/// </summary>
public sealed class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data),
        typeof(object),
        typeof(BindingProxy),
        new UIPropertyMetadata(null));

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
