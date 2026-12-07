using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using DroidLauncher.Core.Adb;
using DroidLauncher.Core.Apps;
using DroidLauncher.Core.Snapshots;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DroidLauncher.App.Services;
using DroidLauncher.Core.Avd;
using DroidLauncher.Core.Emulator;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Images;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Media;
using DroidLauncher.Core.Sdk;
using DroidLauncher.Core.Settings;

namespace DroidLauncher.App.ViewModels;

public enum RowState { Off, Starting, Running }

public sealed partial class AvdRow : ObservableObject
{
    public AvdRow(AvdInfo avd) => Avd = avd;

    public AvdInfo Avd { get; }
    public string Title => Avd.Title;
    public string Subtitle => $"{Avd.AndroidVersion} · {Avd.Image?.VariantName ?? "?"}";
    public bool HasPlayStore => Avd.Image?.HasPlayStore == true;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanLaunch), nameof(IsOn), nameof(CanStop), nameof(CanShell))] private RowState _state;
    /// <summary>"Booting Android…", "Running", …; empty when off.</summary>
    [ObservableProperty] private string _statusText = "";
    /// <summary>adb serial (emulator-5554) when we know it.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanShell))] private string? _serial;
    /// <summary>"2.3 GB RAM in use" while running.</summary>
    [ObservableProperty] private string _memoryText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanStop))] private bool _isStopping;

    public bool CanLaunch => State == RowState.Off;
    public bool IsOn => State != RowState.Off;
    public bool CanStop => IsOn && !IsStopping;
    public bool CanShell => State == RowState.Running && Serial is not null;

    /// <param name="session">Our own launch of this AVD, if any.</param>
    /// <param name="running">What the process scan found, if it's running (whoever started it).</param>
    public void Apply(EmulatorSession? session, RunningEmulator? running)
    {
        session = running?.Session ?? session;
        if (session is { IsActive: true })
        {
            State = session.State == EmulatorState.Running ? RowState.Running : RowState.Starting;
            StatusText = IsStopping ? "Stopping…" : session.StatusText;
            Serial = session.Serial;
        }
        else if (running is not null)
        {
            // Started by another program (or before DroidLauncher was restarted): we see the process, not the boot.
            State = RowState.Running;
            StatusText = IsStopping ? "Stopping…" : "Running";
            Serial = running.Serial;
        }
        else
        {
            State = RowState.Off;
            StatusText = "";
            Serial = null;
            IsStopping = false;
        }
        MemoryText = running is { MemoryMb: > 0 } ? $"{RamCheck.Gb(running.MemoryMb)} RAM in use" : "";
    }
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
    private readonly EmulatorService _emulators;
    private readonly AppInstaller _installer;
    private readonly SnapshotService _snapshots;
    private readonly RootService _root;
    private readonly CaptureService _capture;
    private readonly SettingsStore _settings;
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
        SystemImageService images, SdkEnvironment env, EmulatorService emulators, AppInstaller installer,
        SnapshotService snapshots, RootService root, CaptureService capture, SettingsStore settings) : base(log, dialogs)
    {
        _capture = capture;
        _settings = settings;
        _installer = installer;
        _snapshots = snapshots;
        _root = root;
        _repo = repo;
        _avdManager = avdManager;
        _images = images;
        _env = env;
        _emulators = emulators;
        _emulators.SessionChanged += OnSessionChanged;

        // Emulators can be closed (or started) outside the app at any time, so look again every few seconds.
        // A DispatcherTimer ticks on the UI thread; the slow part (WMI, adb) runs on a background thread.
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _refreshTimer.Tick += async (_, _) => await RefreshRunningAsync();
    }

    // ───────────── Running emulators: status, RAM ─────────────

    private readonly DispatcherTimer _refreshTimer;
    private IReadOnlyList<RunningEmulator> _running = [];
    private bool _refreshing;

    /// <summary>"2 running · emulators use 5.1 GB · 7.9 GB of 15.9 GB free".</summary>
    [ObservableProperty] private string _ramSummary = "";
    [ObservableProperty] private bool _hasRunning;

    private RunningEmulator? RunningOf(string avdName) =>
        _running.FirstOrDefault(r => r.AvdName.Equals(avdName, StringComparison.OrdinalIgnoreCase));

    private async Task RefreshRunningAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            _running = await _emulators.GetRunningAsync();
            foreach (var row in Avds) row.Apply(_emulators.GetSession(row.Avd.Name), RunningOf(row.Avd.Name));
            UpdateRamSummary();
        }
        catch (Exception ex)
        {
            Log.Write(LogLevel.Debug, "app", $"Refreshing running emulators failed: {ex.Message}");
        }
        finally { _refreshing = false; }
    }

    private void UpdateRamSummary()
    {
        var free = $"{RamCheck.Gb(SystemInfo.AvailableRamMb)} of {RamCheck.Gb(SystemInfo.TotalRamMb)} RAM free";
        var count = _running.Count;
        HasRunning = count > 0;
        RamSummary = count == 0
            ? $"No emulators running  ·  {free}"
            : $"{count} running  ·  emulators use {RamCheck.Gb(_running.Sum(r => r.MemoryMb))}  ·  {free}";
    }

    // ───────────── Launch ─────────────

    [RelayCommand]
    private void Launch(AvdRow? row) => Start(row, BootMode.Quick);

    [RelayCommand]
    private void ColdBoot(AvdRow? row) => Start(row, BootMode.Cold);

    private void Start(AvdRow? row, BootMode mode)
    {
        row ??= Selected;
        if (row is null) return;
        try
        {
            // RAM warning: what this device will really use (the emulator may raise hw.ramSize) vs. what's free now.
            var ram = RamEstimate.For(row.Avd, Avds.Select(r => r.Avd));
            var warning = RamCheck.Evaluate(ram, SystemInfo.AvailableRamMb, _running.Count);
            if (warning is not null && !Dialogs.Confirm("Low memory", $"{warning}\n\nLaunch \"{row.Title}\" anyway?"))
                return;

            var session = _emulators.Launch(row.Avd, mode);
            row.Apply(session, null);
        }
        catch (Exception ex)
        {
            Log.Error($"Launching {row.Avd.Name} failed", ex);
            Dialogs.ShowError(ErrorTranslator.ToUserMessage(ex));
            _ = RefreshRunningAsync(); // maybe it was running already: show that
        }
    }

    // ───────────── Stop / shell ─────────────

    // AllowConcurrentExecutions: stopping one emulator (up to 30 s) must not block the Stop button of another.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task StopAsync(AvdRow? row)
    {
        row ??= Selected;
        if (row is null || !row.CanStop) return;
        var stopped = await StopOneAsync(row);
        if (!stopped && Dialogs.Confirm("Emulator not responding",
                $"\"{row.Title}\" did not shut down.\n\nForce it to close? Anything not saved inside Android is lost, " +
                "and the next launch will be a full (cold) boot."))
            _emulators.ForceStop(row.Avd.Name);
        await RefreshRunningAsync();
    }

    [RelayCommand]
    private async Task StopAllAsync()
    {
        var rows = Avds.Where(r => r.CanStop).ToList();
        if (rows.Count == 0) return;
        if (!Dialogs.Confirm("Stop all", $"Stop all {rows.Count} running emulators?")) return;

        var results = await Task.WhenAll(rows.Select(async r => (Row: r, Stopped: await StopOneAsync(r))));
        var stuck = results.Where(x => !x.Stopped).Select(x => x.Row).ToList();
        if (stuck.Count > 0 && Dialogs.Confirm("Emulators not responding",
                $"These did not shut down:\n\n{string.Join("\n", stuck.Select(r => "• " + r.Title))}\n\nForce them to close? Unsaved state is lost."))
            foreach (var r in stuck) _emulators.ForceStop(r.Avd.Name);
        await RefreshRunningAsync();
    }

    private async Task<bool> StopOneAsync(AvdRow row)
    {
        row.IsStopping = true;
        row.StatusText = "Stopping…";
        try
        {
            return await _emulators.StopAsync(row.Avd.Name);
        }
        catch (Exception ex)
        {
            Log.Error($"Stopping {row.Avd.Name} failed", ex);
            return false;
        }
    }

    [RelayCommand]
    private void OpenShell(AvdRow? row)
    {
        row ??= Selected;
        if (row?.Serial is null) return;
        try
        {
            _emulators.OpenShell(row.Avd.Name, row.Serial);
        }
        catch (Exception ex)
        {
            Log.Error("Opening the shell failed", ex);
            Dialogs.ShowError(ErrorTranslator.ToUserMessage(ex));
        }
    }

    // ───────────── Install apps (Phase 4) ─────────────

    [RelayCommand]
    private Task InstallApkAsync(AvdRow? row)
    {
        var files = Dialogs.PickFiles("Install apps", "Android apps (*.apk, *.xapk)|*.apk;*.xapk|All files|*.*");
        return files.Count == 0 ? Task.CompletedTask : InstallFilesAsync(files, row ?? Selected);
    }

    /// <summary>
    /// Which device dropped files go to: the device they were dropped on; otherwise the selected device if it runs;
    /// otherwise the only running device. Returns null and a reason when there's no usable target.
    /// </summary>
    private AvdRow? ResolveInstallTarget(AvdRow? droppedOn, out string? problem)
    {
        problem = null;
        var running = Avds.Where(r => r.IsOn).ToList();
        var target = droppedOn ?? (Selected is { IsOn: true } ? Selected : running.Count == 1 ? running[0] : null);
        if (target is null)
            problem = running.Count == 0
                ? "No virtual device is running. Launch one first, then drop the app again."
                : "Several devices are running. Drop the file onto the device in the list you want to install it on.";
        else if (!target.IsOn)
            problem = $"\"{target.Title}\" isn't running. Launch it first, then drop the app again.";
        else if (target.State != RowState.Running)
            problem = $"\"{target.Title}\" is still starting. Wait until it shows Running, then try again.";
        else if (target.Serial is null)
            problem = $"\"{target.Title}\" can't be reached through adb yet. Wait a few seconds and try again.";
        return problem is null ? target : null;
    }

    /// <summary>Text for the drop overlay while files are dragged over the page.</summary>
    public (string Text, bool CanDrop) DropHint(AvdRow? droppedOn, IReadOnlyList<string> paths)
    {
        if (IsBusy) return ("Please wait until the current task has finished.", false);
        if (!ExpandDropped(paths).Any(InstallPlanner.IsSupported))
            return ("Only Android apps can be installed here: .apk files (also several parts of one split app), or .xapk files.", false);
        var target = ResolveInstallTarget(droppedOn, out var problem);
        return target is null ? (problem!, false) : ($"Drop to install on {target.Title}", true);
    }

    /// <summary>A dropped folder counts as the .apk/.xapk files directly inside it (a folder of split APKs).</summary>
    private static List<string> ExpandDropped(IEnumerable<string> paths) =>
        paths.SelectMany(p => Directory.Exists(p)
                ? Directory.EnumerateFiles(p).Where(InstallPlanner.IsSupported)
                : [p])
            .ToList();

    public async Task InstallFilesAsync(IReadOnlyList<string> paths, AvdRow? droppedOn)
    {
        var files = ExpandDropped(paths);
        var unsupported = files.Where(f => !InstallPlanner.IsSupported(f)).Select(f => Path.GetFileName(f)).ToList();
        var apks = files.Where(f => Path.GetExtension(f).Equals(".apk", StringComparison.OrdinalIgnoreCase)).ToList();
        var xapks = files.Where(f => Path.GetExtension(f).Equals(".xapk", StringComparison.OrdinalIgnoreCase)).ToList();
        if (apks.Count + xapks.Count == 0)
        {
            Dialogs.ShowError("Only .apk and .xapk files can be installed." + (unsupported.Count > 0 ? $"\n\nNot an app: {string.Join(", ", unsupported)}" : ""));
            return;
        }

        var target = ResolveInstallTarget(droppedOn, out var problem);
        if (target is null) { Dialogs.ShowError(problem!); return; }
        var serial = target.Serial!;

        var asSplit = InstallPlanner.Classify(apks) switch
        {
            ApkGrouping.SplitSet => true,
            ApkGrouping.Ambiguous => Dialogs.Confirm("Split APK?",
                $"You dropped {apks.Count} .apk files:\n\n{string.Join("\n", apks.Select(a => "• " + Path.GetFileName(a)))}\n\n" +
                "Are they parts of ONE app (a split APK)?\n\nYes: install them together as one app.\nNo: install each file as a separate app."),
            _ => false,
        };

        await RunBusyAsync($"Installing on {target.Title}…", async (ct, progress) =>
        {
            var temp = AppInstaller.NewTempFolder();
            var outcomes = new List<InstallOutcome>();
            var unreadable = new List<string>();
            try
            {
                var jobs = InstallPlanner.PlanApks(apks, asSplit).ToList();
                foreach (var x in xapks)
                {
                    try
                    {
                        var dir = Path.Combine(temp, Path.GetFileNameWithoutExtension(x));
                        jobs.Add(await Task.Run(() => InstallPlanner.PlanXapk(x, dir, s => progress.Report(new(null, s)), ct), ct));
                    }
                    catch (DroidLauncherException ex)
                    {
                        Log.Warn($"{ex.UserMessage} ({ex.Message})");
                        unreadable.Add(ex.UserMessage);
                    }
                }

                foreach (var job in jobs)
                {
                    var outcome = await _installer.InstallAsync(serial, job, InstallRetry.None, progress, ct);
                    outcomes.Add(await RetryIfWantedAsync(serial, outcome, progress, ct));
                }
            }
            finally
            {
                _installer.Cleanup(temp);
            }
            ShowInstallSummary(target, outcomes, unreadable, unsupported);
        });
    }

    /// <summary>When Android's refusal has a known fix (downgrade, uninstall first, …), ask and try again.</summary>
    private async Task<InstallOutcome> RetryIfWantedAsync(string serial, InstallOutcome outcome,
        IProgress<OperationProgress> progress, CancellationToken ct)
    {
        for (int round = 0; round < 3 && outcome.Failure is { Retry: not InstallRetry.None } f; round++)
        {
            if (!Dialogs.Confirm("Install problem", $"{outcome.Job.Title}\n\n{f.UserMessage}\n\n{f.RetryQuestion}")) break;

            if (f.Retry == InstallRetry.UninstallFirst)
            {
                var package = f.PackageName ?? outcome.Job.PackageName;
                if (package is null) break;
                progress.Report(new(null, $"Uninstalling {package}…"));
                if (!await _installer.UninstallAsync(serial, package, ct))
                    return outcome with { Failure = f with { UserMessage = f.UserMessage + " Uninstalling the installed copy failed as well.", Retry = InstallRetry.None } };
                outcome = await _installer.InstallAsync(serial, outcome.Job, InstallRetry.None, progress, ct);
            }
            else
            {
                outcome = await _installer.InstallAsync(serial, outcome.Job, f.Retry, progress, ct);
            }
        }
        return outcome;
    }

    private void ShowInstallSummary(AvdRow target, List<InstallOutcome> outcomes, List<string> unreadable, List<string> unsupported)
    {
        var ok = outcomes.Where(o => o.Success).ToList();
        var failed = outcomes.Where(o => !o.Success).ToList();
        if (failed.Count == 0 && unreadable.Count == 0 && unsupported.Count == 0 && ok.Count == 1)
        {
            var obb = ok[0].Job.Obbs.Count > 0 ? " Its game data was copied too." : "";
            Dialogs.ShowInfo($"\"{ok[0].Job.Title}\" was installed on {target.Title}.{obb}\n\nYou'll find it in the app drawer (swipe up on the home screen).");
            return;
        }

        var lines = new List<string>();
        lines.AddRange(ok.Select(o => $"✔ {o.Job.Title}"));
        lines.AddRange(failed.Select(o => $"✘ {o.Job.Title}: {o.Failure!.UserMessage}"));
        lines.AddRange(unreadable.Select(u => $"✘ {u}"));
        if (unsupported.Count > 0) lines.Add($"Skipped (not .apk/.xapk): {string.Join(", ", unsupported)}");
        var text = $"Installed {ok.Count} of {outcomes.Count + unreadable.Count} on {target.Title}:\n\n{string.Join("\n\n", lines)}";
        if (ok.Count == 0) Dialogs.ShowError(text); else Dialogs.ShowInfo(text);
    }

    /// <summary>Comes from a background thread: hop to the UI thread before touching bound properties.</summary>
    private void OnSessionChanged(EmulatorSession session)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            var row = Avds.FirstOrDefault(r => r.Avd.Name.Equals(session.AvdName, StringComparison.OrdinalIgnoreCase));
            row?.Apply(session, session.IsActive ? RunningOf(session.AvdName) : null);
            if (session.State == EmulatorState.Failed && session.ErrorMessage is not null)
                Dialogs.ShowError($"\"{row?.Title ?? session.AvdName}\" could not start.\n\n{session.ErrorMessage}");
            if (!session.IsActive) _ = RefreshRunningAsync();
        });
    }

    public Task OnActivatedAsync()
    {
        ReloadList();
        _refreshTimer.Start();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void ReloadList(string? select = null)
    {
        var keep = select ?? Selected?.Avd.Name;
        Avds.Clear();
        foreach (var a in _repo.List())
        {
            var row = new AvdRow(a);
            row.Apply(_emulators.GetSession(a.Name), RunningOf(a.Name));
            Avds.Add(row);
        }
        Selected = Avds.FirstOrDefault(r => r.Avd.Name == keep) ?? Avds.FirstOrDefault();
        UpdateRecordingTexts(); // new row objects: show recordings that are still going
        _ = RefreshRunningAsync();
    }

    partial void OnSelectedChanged(AvdRow? value)
    {
        Editor = value is null ? null : new AvdSettingsEditor(AvdSettings.ReadFrom(AvdConfigFile.Load(value.Avd.ConfigPath)), _env.Sdk?.Root);
        if (value is not null && Editor is not null)
        {
            var ram = RamEstimate.For(value.Avd, Avds.Select(r => r.Avd));
            Editor.RamNote = ram.IsRaised
                ? $"ⓘ The emulator actually gives this device {ram.EffectiveMb} MB: it raises RAM to a minimum for this system image ({ram.Source}). " +
                  $"Values below {ram.EffectiveMb} MB have no effect."
                : null;
        }
        if (value is not null) IsCreating = false;
        OnSelectedForTools(value);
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
        if (Dialogs.Confirm("Device created",
                $"\"{avd.Name}\" was created.\n\n{NewImage.Api.FriendlyName}, {NewImage.VariantName}, {NewDevice.Name}.\n\nLaunch it now?"))
            Launch(Selected);
    });
}
