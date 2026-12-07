using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DroidLauncher.App.Services;
using DroidLauncher.Core.Avd;
using DroidLauncher.Core.Images;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Sdk;

namespace DroidLauncher.App.ViewModels;

public sealed partial class AvdRow : ObservableObject
{
    public AvdRow(AvdInfo avd, bool running)
    {
        Avd = avd;
        _isRunning = running;
    }
    public AvdInfo Avd { get; }
    public string Title => Avd.Title;
    public string Subtitle => $"{Avd.AndroidVersion} · {Avd.Image?.VariantName ?? "?"}";
    public bool HasPlayStore => Avd.Image?.HasPlayStore == true;
    [ObservableProperty] private bool _isRunning;
}

/// <summary>
/// Virtual devices page: the AVD list, the "New device" form, and the settings editor of the selected AVD.
/// </summary>
public sealed partial class DevicesViewModel : BusyViewModel, IActivatable
{
    private readonly AvdRepository _repo;
    private readonly AvdManagerService _avdManager;
    private readonly SystemImageService _images;
    private readonly SdkEnvironment _env;
    private IReadOnlyList<DeviceProfile> _allDevices = [];
    private bool _nameEditedByUser;

    public ObservableCollection<AvdRow> Avds { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection))] private AvdRow? _selected;
    public bool HasSelection => Selected is not null && !IsCreating;

    /// <summary>Settings form of the selected AVD.</summary>
    [ObservableProperty] private AvdSettingsEditor? _editor;

    // ── New device form ──
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection))] private bool _isCreating;
    public ObservableCollection<SystemImage> InstalledImages { get; } = [];
    public ObservableCollection<DeviceProfile> Devices { get; } = [];
    [ObservableProperty] private SystemImage? _newImage;
    [ObservableProperty] private DeviceProfile? _newDevice;
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string? _newNameProblem;
    [ObservableProperty] private bool _showAllDeviceTypes;
    [ObservableProperty] private AvdSettingsEditor? _newSettings;

    public DevicesViewModel(AppLog log, IDialogService dialogs, AvdRepository repo, AvdManagerService avdManager,
        SystemImageService images, SdkEnvironment env) : base(log, dialogs)
    {
        _repo = repo;
        _avdManager = avdManager;
        _images = images;
        _env = env;
    }

    public Task OnActivatedAsync()
    {
        ReloadList();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void ReloadList(string? select = null)
    {
        var keep = select ?? Selected?.Avd.Name;
        var running = _repo.RunningAvdNames();
        Avds.Clear();
        foreach (var a in _repo.List()) Avds.Add(new AvdRow(a, running.Contains(a.Name)));
        Selected = Avds.FirstOrDefault(r => r.Avd.Name == keep) ?? Avds.FirstOrDefault();
    }

    partial void OnSelectedChanged(AvdRow? value)
    {
        Editor = value is null ? null : new AvdSettingsEditor(AvdSettings.ReadFrom(AvdConfigFile.Load(value.Avd.ConfigPath)), _env.Sdk?.Root);
        if (value is not null) IsCreating = false;
    }

    // ───────────── Settings editor ─────────────

    [RelayCommand]
    private Task SaveSettingsAsync() => RunBusyAsync("Saving settings…", async (ct, _) =>
    {
        if (Selected is null || Editor is null) return;
        if (Editor.HasProblems) { Dialogs.ShowError(Editor.Problems); return; }

        var newSettings = Editor.ToSettings();
        var old = AvdSettings.ReadFrom(AvdConfigFile.Load(Selected.Avd.ConfigPath));
        if (old.SdCardMb != newSettings.SdCardMb && old.SdCardMb > 0 &&
            !Dialogs.Confirm("SD card", "Changing the SD card size creates a new, empty SD card. Files on the current SD card will be lost.\n\nContinue?"))
            return;

        var backup = await _avdManager.SaveSettingsAsync(Selected.Avd, newSettings, ct);
        Dialogs.ShowInfo($"Settings saved.{(backup is null ? "" : $"\n\nThe previous config.ini was backed up as:\n{System.IO.Path.GetFileName(backup)}")}");
    });

    [RelayCommand]
    private void RevertSettings() => OnSelectedChanged(Selected);

    [RelayCommand]
    private Task DeleteAsync() => RunBusyAsync("Deleting virtual device…", async (ct, _) =>
    {
        if (Selected is null) return;
        if (!Dialogs.Confirm("Delete virtual device",
                $"Delete \"{Selected.Title}\"?\n\nIts folder, including all apps, data, snapshots and the SD card, is permanently removed:\n{Selected.Avd.Directory}"))
            return;
        await _avdManager.DeleteAsync(Selected.Avd, ct);
        Log.Info($"Deleted AVD {Selected.Avd.Name}");
        ReloadList();
    });

    [RelayCommand]
    private void OpenFolder()
    {
        if (Selected is not null) Process.Start(new ProcessStartInfo { FileName = Selected.Avd.Directory, UseShellExecute = true });
    }

    // ───────────── New device ─────────────

    [RelayCommand]
    private Task StartCreateAsync() => RunBusyAsync("Loading device models…", async (ct, _) =>
    {
        InstalledImages.Clear();
        foreach (var img in _images.ScanInstalled().OrderByDescending(i => i.Api).ThenBy(i => i.Variant))
            InstalledImages.Add(img);
        if (InstalledImages.Count == 0)
        {
            Dialogs.ShowInfo("No system image is installed yet. Install one on the System images page first (for example Android 16, Google APIs).");
            return;
        }

        _allDevices = await _avdManager.ListDevicesAsync(ct);
        FillDevices();

        NewImage = InstalledImages[0];
        NewDevice = Devices.FirstOrDefault(d => d.Id == "pixel_7") ?? Devices.FirstOrDefault();
        NewSettings = new AvdSettingsEditor(new AvdSettings(), _env.Sdk?.Root);
        _nameEditedByUser = false;
        SuggestName();
        Selected = null;
        IsCreating = true;
    });

    partial void OnShowAllDeviceTypesChanged(bool value) => FillDevices();

    private void FillDevices()
    {
        var keep = NewDevice?.Id;
        Devices.Clear();
        foreach (var d in _allDevices
                     .Where(d => ShowAllDeviceTypes || d.IsPhoneOrTablet)
                     .OrderBy(d => d.Category).ThenBy(d => d.Oem != "Google").ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            Devices.Add(d);
        NewDevice = Devices.FirstOrDefault(d => d.Id == keep) ?? Devices.FirstOrDefault();
    }

    partial void OnNewImageChanged(SystemImage? value) => SuggestName();
    partial void OnNewDeviceChanged(DeviceProfile? value)
    {
        SuggestName();
        // Tablets get a bit more RAM by default.
        if (NewSettings is not null && value is not null)
            NewSettings.RamMb = value.Category == "Tablet" ? 4096 : 2048;
    }

    partial void OnNewNameChanged(string value)
    {
        NewNameProblem = _avdManager.ValidateName(value);
    }

    /// <summary>Called by the view when you type in the name box, so we stop overwriting your name.</summary>
    public void MarkNameEdited() => _nameEditedByUser = true;

    private void SuggestName()
    {
        if (_nameEditedByUser || NewImage is null || NewDevice is null) return;
        var baseName = $"{NewDevice.Name}_API_{NewImage.Api.ApiText}{(NewImage.HasPlayStore ? "_Play" : "")}";
        baseName = new string(baseName.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '_').ToArray());
        var name = baseName;
        for (int i = 2; _avdManager.ValidateName(name) is not null && i < 100; i++) name = $"{baseName}_{i}";
        NewName = name;
    }

    [RelayCommand]
    private void CancelCreate()
    {
        IsCreating = false;
        Selected ??= Avds.FirstOrDefault();
    }

    [RelayCommand]
    private Task CreateAsync() => RunBusyAsync("Creating virtual device…", async (ct, progress) =>
    {
        if (NewImage is null || NewDevice is null || NewSettings is null) return;
        if (NewNameProblem is not null) { Dialogs.ShowError(NewNameProblem); return; }
        if (NewSettings.HasProblems) { Dialogs.ShowError(NewSettings.Problems); return; }

        var avd = await _avdManager.CreateAsync(NewName, NewImage, NewDevice, NewSettings.ToSettings(), progress, ct);
        IsCreating = false;
        ReloadList(avd.Name);
        Dialogs.ShowInfo($"\"{avd.Name}\" was created.\n\n{NewImage.Api.FriendlyName}, {NewImage.VariantName}, {NewDevice.Name}.\n\nLaunching comes in the next phase. For now you can review its settings here.");
    });
}
