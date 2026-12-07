using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DroidLauncher.App.ViewModels;

/// <summary>An entry in the left navigation bar.</summary>
public sealed record NavItem(string Title, string Glyph, object Page);

/// <summary>
/// The shell: navigation + log panel. The content area shows SelectedItem.Page;
/// WPF picks the matching View through the DataTemplates in MainWindow.xaml (ViewModel type → View).
///
/// The sidebar has two lists: the main pages at the top and Setup at the bottom.
/// Each list has its own selection property; picking in one clears the other, and both feed SelectedItem.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public ObservableCollection<NavItem> NavItems { get; } = [];
    public ObservableCollection<NavItem> FooterItems { get; } = [];
    /// <summary>All pages in sidebar order (top, then bottom). Used by the --page developer option.</summary>
    public IReadOnlyList<NavItem> AllItems => [.. NavItems, .. FooterItems];

    public LogViewModel Log { get; }
    public SetupViewModel Setup { get; }

    [ObservableProperty] private NavItem? _selectedItem;
    [ObservableProperty] private NavItem? _selectedTop;
    [ObservableProperty] private NavItem? _selectedBottom;

    public MainViewModel(LogViewModel log, SetupViewModel setup, ImagesViewModel images, DevicesViewModel devices, SettingsViewModel settings)
    {
        Log = log;
        Setup = setup;
        NavItems.Add(new NavItem("Virtual devices", "", devices));  // cell phone
        NavItems.Add(new NavItem("System images", "", images));     // download
        FooterItems.Add(new NavItem("Settings", "", settings));   // paint palette
        FooterItems.Add(new NavItem("Setup", "", setup));           // gear

        // Start on Virtual devices, unless the SDK isn't installed yet (then nothing else would work).
        Navigate(setup.IsSdkInstalled ? NavItems[0] : FooterItems.First(f => f.Page == setup));
    }

    public void Navigate(NavItem item)
    {
        if (NavItems.Contains(item)) SelectedTop = item;
        else SelectedBottom = item;
    }

    partial void OnSelectedTopChanged(NavItem? value)
    {
        if (value is null) return;
        SelectedBottom = null;
        SelectedItem = value;
    }

    partial void OnSelectedBottomChanged(NavItem? value)
    {
        if (value is null) return;
        SelectedTop = null;
        SelectedItem = value;
    }

    // When you open a page, let it load or refresh its data.
    async partial void OnSelectedItemChanged(NavItem? value)
    {
        if (value?.Page is IActivatable page) await page.OnActivatedAsync();
    }
}
