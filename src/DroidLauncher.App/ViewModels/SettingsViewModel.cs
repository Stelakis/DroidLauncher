using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DroidLauncher.App.Services;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Media;
using DroidLauncher.Core.Settings;

namespace DroidLauncher.App.ViewModels;

public sealed record Choice(string Value, string Label);

/// <summary>
/// Settings page. Everything is stored in %APPDATA%\DroidLauncher\settings.json the moment you change it
/// (SettingsStore writes a temp file and swaps it in, so the file is never half-written).
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject, IActivatable
{
    private readonly SettingsStore _store;
    private readonly IDialogService _dialogs;
    private readonly AppLog _log;
    private bool _loading;

    public IReadOnlyList<Choice> AppThemes { get; } =
    [
        new("System", "Follow Windows"),
        new("Light", "Light"),
        new("Dark", "Dark"),
    ];

    public IReadOnlyList<Choice> EmulatorThemes { get; } =
    [
        new(nameof(EmulatorThemeChoice.LeaveAsIs), "Leave as is (change it in the emulator's Extended Controls)"),
        new(nameof(EmulatorThemeChoice.FollowWindows), "Follow Windows"),
        new(nameof(EmulatorThemeChoice.Light), "Light"),
        new(nameof(EmulatorThemeChoice.Dark), "Dark"),
    ];

    [ObservableProperty] private string _appTheme;
    [ObservableProperty] private string _emulatorTheme;
    [ObservableProperty] private string _emulatorThemeNow = "";
    [ObservableProperty] private string _captureFolder = "";

    public string SettingsFile => Path.Combine(_store.Directory, "settings.json");

    public SettingsViewModel(SettingsStore store, IDialogService dialogs, AppLog log)
    {
        _store = store;
        _dialogs = dialogs;
        _log = log;
        _loading = true;
        _appTheme = AppSettings.NormalizeTheme(store.Settings.Theme);
        _emulatorTheme = EmulatorWindowTheme.Parse(store.Settings.EmulatorTheme).ToString();
        _loading = false;
        RefreshInfo();
    }

    public Task OnActivatedAsync()
    {
        RefreshInfo();
        return Task.CompletedTask;
    }

    private void RefreshInfo()
    {
        CaptureFolder = _store.Settings.CaptureFolder ?? CaptureService.DefaultFolder;
        try { EmulatorThemeNow = $"Emulator theme right now: {EmulatorWindowTheme.Current()}"; }
        catch (Exception ex) { EmulatorThemeNow = ""; _log.Warn($"Reading the emulator theme failed: {ex.Message}"); }
    }

    /// <summary>WPF's Fluent theme can switch between light and dark while the app runs.</summary>
    public static void ApplyAppTheme(string theme)
    {
#pragma warning disable WPF0001 // ThemeMode is marked experimental in .NET 9/10
        if (Application.Current is { } app) app.ThemeMode = new ThemeMode(AppSettings.NormalizeTheme(theme));
#pragma warning restore WPF0001
    }

    partial void OnAppThemeChanged(string value)
    {
        if (_loading) return;
        ApplyAppTheme(value);
        Save(s => s.Theme = value);
    }

    partial void OnEmulatorThemeChanged(string value)
    {
        if (_loading) return;
        Save(s => s.EmulatorTheme = value);
        if (value != nameof(EmulatorThemeChoice.LeaveAsIs))
            _log.Info("The emulator window theme is applied at the next launch (emulators that are open now keep theirs).");
    }

    [RelayCommand]
    private void BrowseCaptureFolder()
    {
        var folder = _dialogs.PickFolder("Folder for screenshots and recordings", CaptureFolder);
        if (folder is null) return;
        Save(s => s.CaptureFolder = folder);
        RefreshInfo();
    }

    [RelayCommand]
    private void ResetCaptureFolder()
    {
        Save(s => s.CaptureFolder = null);
        RefreshInfo();
    }

    [RelayCommand]
    private void OpenCaptureFolder()
    {
        Directory.CreateDirectory(CaptureFolder);
        Process.Start(new ProcessStartInfo { FileName = CaptureFolder, UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenSettingsFolder()
    {
        if (File.Exists(SettingsFile))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{SettingsFile}\"") { UseShellExecute = false });
        else
            Process.Start(new ProcessStartInfo { FileName = _store.Directory, UseShellExecute = true });
    }

    private void Save(Action<AppSettings> change)
    {
        change(_store.Settings);
        try
        {
            _store.Save();
        }
        catch (Exception ex)
        {
            _log.Error("Saving settings.json failed", ex);
            _dialogs.ShowError($"The setting couldn't be saved to {SettingsFile}. See the log for details.");
        }
    }
}
