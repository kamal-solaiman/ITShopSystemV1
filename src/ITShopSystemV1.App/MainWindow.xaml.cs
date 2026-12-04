using System.Windows;
using ITShopSystemV1.App.ViewModels;

namespace ITShopSystemV1.App;

public partial class MainWindow : Window
{
    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
    }
}
