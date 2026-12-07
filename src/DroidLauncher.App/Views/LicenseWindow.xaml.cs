using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using DroidLauncher.Core.Sdk;

namespace DroidLauncher.App.Views;

/// <summary>Shows a license/terms text and returns true only if you click Accept.</summary>
public partial class LicenseWindow : Window
{
    /// <summary>Classic sdkmanager: one license from "sdkmanager --licenses".</summary>
    public LicenseWindow(SdkLicense license)
        : this($"License {license.Index} of {license.Count}: {license.Id}",
               "Please read the license below. sdkmanager will only receive \"yes\" if you click Accept.",
               license.Text, url: null, acceptText: "Accept")
    { }

    public LicenseWindow(string header, string intro, string body, string? url, string acceptText)
    {
        InitializeComponent();
        Header.Text = header;
        Intro.Text = intro;
        Body.Text = body;
        AcceptButton.Content = acceptText;
        if (url is not null)
        {
            Link.NavigateUri = new Uri(url);
            LinkText.Text = url;
            LinkLine.Visibility = Visibility.Visible;
        }
    }

    private void Link_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo { FileName = e.Uri.AbsoluteUri, UseShellExecute = true }); // opens your browser
        e.Handled = true;
    }

    private void Accept_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void Decline_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
