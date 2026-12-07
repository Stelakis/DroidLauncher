using System.Windows;
using DroidLauncher.App.Views;
using DroidLauncher.Core.Sdk;
using Microsoft.Win32;

namespace DroidLauncher.App.Services;

/// <summary>
/// View models must not create windows themselves: that would tie them to WPF and make them untestable.
/// They ask this service instead ("show an error", "ask yes/no", "pick a folder").
/// </summary>
public interface IDialogService
{
    void ShowError(string message);
    void ShowInfo(string message);
    bool Confirm(string title, string message);
    bool ShowLicense(SdkLicense license);
    /// <summary>Shows the Android SDK Terms (new Android CLI). True = "I agree".</summary>
    bool ShowSdkTerms();
    string? PickFolder(string title, string? initialDirectory = null);
    /// <summary>Multi-select file picker; empty if cancelled. <paramref name="filter"/> like "APK files|*.apk;*.xapk".</summary>
    IReadOnlyList<string> PickFiles(string title, string filter);
    /// <summary>Asks for a line of text; <paramref name="validate"/> returns null when it's fine. Null if cancelled.</summary>
    string? AskText(string title, string prompt, string initial, Func<string, string?> validate);
}

public sealed class DialogService : IDialogService
{
    private static Window? Owner => Application.Current?.MainWindow;

    public void ShowError(string message) => OnUi(() =>
        Box(message, "DroidLauncher", MessageBoxButton.OK, MessageBoxImage.Warning));

    public void ShowInfo(string message) => OnUi(() =>
        Box(message, "DroidLauncher", MessageBoxButton.OK, MessageBoxImage.Information));

    public bool Confirm(string title, string message) => OnUi(() =>
        Box(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);

    private static MessageBoxResult Box(string text, string caption, MessageBoxButton buttons, MessageBoxImage icon) =>
        Owner is { IsLoaded: true } owner
            ? MessageBox.Show(owner, text, caption, buttons, icon)
            : MessageBox.Show(text, caption, buttons, icon);

    public bool ShowLicense(SdkLicense license) => OnUi(() =>
        new LicenseWindow(license) { Owner = Owner }.ShowDialog() == true);

    public bool ShowSdkTerms() => OnUi(() => new LicenseWindow(
        header: "Android SDK Terms and License Agreement",
        intro: "The Android SDK tools are licensed by Google. Using them to install packages means you agree to these terms. " +
               "Please open and read the full text before agreeing.",
        body:
            "Full terms: " + LicenseService.TermsUrl + "\n\n" +
            "• The SDK packages (Platform-Tools, Emulator, system images, …) are downloaded from Google and are covered by these terms.\n" +
            "• Some system images (e.g. Google Play images) contain Google apps and may come with additional Google terms.\n" +
            "• DroidLauncher runs Google's Android CLI with --no-metrics, so no usage statistics are sent to Google.\n\n" +
            "DroidLauncher remembers your answer. You can review the terms again from the Setup page.",
        url: LicenseService.TermsUrl,
        acceptText: "I agree") { Owner = Owner }.ShowDialog() == true);

    public string? PickFolder(string title, string? initialDirectory = null) => OnUi(() =>
    {
        var dialog = new OpenFolderDialog { Title = title };
        if (initialDirectory is not null && System.IO.Directory.Exists(initialDirectory)) dialog.InitialDirectory = initialDirectory;
        return dialog.ShowDialog(Owner) == true ? dialog.FolderName : null;
    });

    public IReadOnlyList<string> PickFiles(string title, string filter) => OnUi(() =>
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, Multiselect = true };
        return dialog.ShowDialog(Owner) == true ? dialog.FileNames : (IReadOnlyList<string>)[];
    });

    public string? AskText(string title, string prompt, string initial, Func<string, string?> validate) => OnUi(() =>
    {
        var w = new InputWindow(title, prompt, initial, validate) { Owner = Owner };
        return w.ShowDialog() == true ? w.Value : null;
    });

    // Dialogs must be shown on the UI thread; this makes the service safe to call from anywhere.
    private static T OnUi<T>(Func<T> f) =>
        Application.Current.Dispatcher.CheckAccess() ? f() : Application.Current.Dispatcher.Invoke(f);
    private static void OnUi(Action a) => OnUi(() => { a(); return 0; });
}
