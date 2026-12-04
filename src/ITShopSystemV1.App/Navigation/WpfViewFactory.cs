using System.Windows;
using ITShopSystemV1.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace ITShopSystemV1.App.Navigation;

/// <summary>
/// Instantiates WPF Views and attaches their resolved ViewModel as DataContext.
/// </summary>
public sealed class WpfViewFactory : IViewFactory
{
    private readonly IServiceProvider _serviceProvider;

    public WpfViewFactory(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
    }

    public object CreateView(Type viewType, object viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewType);
        ArgumentNullException.ThrowIfNull(viewModel);

        var view = _serviceProvider.GetService(viewType)
            ?? ActivatorUtilities.CreateInstance(_serviceProvider, viewType);

        if (view is FrameworkElement element)
        {
            element.DataContext = viewModel;
        }

        return view;
    }
}
