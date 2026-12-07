using System.Windows;
using DroidLauncher.Core.Sdk;

namespace DroidLauncher.App.Views;

public partial class LicenseWindow : Window
{
    public LicenseWindow(SdkLicense license)
    {
        InitializeComponent();
        Header.Text = $"License {license.Index} of {license.Count}: {license.Id}";
        Body.Text = license.Text;
    }

    private void Accept_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void Decline_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
