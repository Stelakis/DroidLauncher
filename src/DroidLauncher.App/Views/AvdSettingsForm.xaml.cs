using System.Windows;
using System.Windows.Controls;

namespace DroidLauncher.App.Views;

/// <summary>The AVD settings form. DataContext = AvdSettingsEditor.</summary>
public partial class AvdSettingsForm : UserControl
{
    public static readonly DependencyProperty ShowScreenSectionProperty =
        DependencyProperty.Register(nameof(ShowScreenSection), typeof(bool), typeof(AvdSettingsForm), new PropertyMetadata(true));

    /// <summary>False in the "new device" form, where the screen comes from the chosen device profile.</summary>
    public bool ShowScreenSection
    {
        get => (bool)GetValue(ShowScreenSectionProperty);
        set => SetValue(ShowScreenSectionProperty, value);
    }

    public AvdSettingsForm() => InitializeComponent();
}
