namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Creates a UI view instance and binds it to its resolved ViewModel.
/// Abstracted to keep navigation logic testable without WPF UI dependencies.
/// </summary>
public interface IViewFactory
{
    object CreateView(Type viewType, object viewModel);
}
