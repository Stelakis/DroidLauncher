using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DroidLauncher.App.ViewModels;

/// <summary>An entry in the left navigation bar.</summary>
public sealed record NavItem(string Title, string Glyph, object Page);

/// <summary>
/// The shell: navigation + log panel. The content area shows SelectedItem.Page;
/// WPF picks the matching View through the DataTemplates in MainWindow.xaml (ViewModel type → View).
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public ObservableCollection<NavItem> NavItems { get; } = [];
    public LogViewModel Log { get; }
    public SetupViewModel Setup { get; }

    [ObservableProperty] private NavItem? _selectedItem;

    public MainViewModel(LogViewModel log, SetupViewModel setup)
    {
        Log = log;
        Setup = setup;
        NavItems.Add(new NavItem("Setup", "", setup));  // gear icon
        SelectedItem = NavItems[0];
    }
}
