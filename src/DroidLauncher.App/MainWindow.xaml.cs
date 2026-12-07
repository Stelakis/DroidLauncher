using System.Windows;
using DroidLauncher.App.ViewModels;

namespace DroidLauncher.App;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        // Run the setup checks once the window is visible, so startup itself stays instant.
        Loaded += async (_, _) => await viewModel.Setup.InitializeAsync();
    }
}
