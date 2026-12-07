using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DroidLauncher.Core.Adb;
using DroidLauncher.Core.Snapshots;

namespace DroidLauncher.App.ViewModels;

/// <summary>One snapshot in the list, with a small thumbnail of the screen at the time it was saved.</summary>
public sealed class SnapshotRow
{
    public SnapshotRow(SnapshotInfo info)
    {
        Info = info;
        Thumbnail = LoadThumbnail(info.ScreenshotPath);
    }

    public SnapshotInfo Info { get; }
    public string Title => Info.DisplayName;
    public string Details => Info.IsQuickBoot
        ? $"{Info.SavedAt:g}  ·  deleting it makes the next launch a cold boot"
        : $"{Info.SavedAt:g}  ·  {Info.SizeBytes / 1024.0 / 1024 / 1024:0.0#} GB on disk";
    public ImageSource? Thumbnail { get; }

    private static BitmapImage? LoadThumbnail(string? path)
    {
        if (path is null) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;              // read now and release the file (so it can be deleted)
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache; // a re-saved snapshot has a new picture under the same path
            bmp.DecodePixelWidth = 72;                                // don't keep a full 1080×2400 image in memory
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception) { return null; }
    }
}

/// <summary>Snapshots and adb root for the selected device (Phase 5).</summary>
public sealed partial class DevicesViewModel
{
    public ObservableCollection<SnapshotRow> Snapshots { get; } = [];
    [ObservableProperty] private string _newSnapshotName = SnapshotService.SuggestName();
    [ObservableProperty] private string? _newSnapshotProblem;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanToggleRoot), nameof(RootButtonText), nameof(IsRoot))]
    private RootState _rootState;
    [ObservableProperty] private string _rootText = "";
    public bool CanToggleRoot => RootState is RootState.On or RootState.Off;
    public bool IsRoot => RootState == RootState.On;
    public string RootButtonText => RootState == RootState.On ? "Disable root" : "Enable root";

    private AvdRow? _watchedRow;

    /// <summary>Called when the selection changes: show that device's snapshots and root state.</summary>
    private void OnSelectedForTools(AvdRow? row)
    {
        if (_watchedRow is not null) _watchedRow.PropertyChanged -= WatchedRowChanged;
        _watchedRow = row;
        if (row is not null) row.PropertyChanged += WatchedRowChanged;
        ReloadSnapshots();
        _ = RefreshRootAsync();
    }

    // When the selected device starts or stops, its snapshot actions and root state change with it.
    private void WatchedRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AvdRow.State))
        {
            ReloadSnapshots();
            _ = RefreshRootAsync();
        }
    }

    [RelayCommand]
    private void ReloadSnapshots()
    {
        Snapshots.Clear();
        if (Selected is null) return;
        foreach (var s in SnapshotService.List(Selected.Avd)) Snapshots.Add(new SnapshotRow(s));
        NewSnapshotName = SnapshotService.SuggestName();
        OnNewSnapshotNameChanged(NewSnapshotName);
    }

    partial void OnNewSnapshotNameChanged(string value) =>
        NewSnapshotProblem = SnapshotService.ValidateName(value, Snapshots.Select(r => r.Info));

    private bool RequireRunning(string action, out string serial)
    {
        serial = Selected?.Serial ?? "";
        if (Selected is { CanShell: true }) return true;
        Dialogs.ShowError($"A snapshot can only be {action} while the device is running (and has finished booting).");
        return false;
    }

    [RelayCommand]
    private Task SaveSnapshotAsync() => RunBusyAsync("Saving snapshot… (the device's memory is written to disk; this takes 10–30 s)", async (ct, _) =>
    {
        if (!RequireRunning("saved", out var serial)) return;
        var problem = SnapshotService.ValidateName(NewSnapshotName, Snapshots.Select(r => r.Info));
        if (problem is not null) { Dialogs.ShowError(problem); return; }
        await _snapshots.SaveAsync(serial, NewSnapshotName, ct);
        ReloadSnapshots();
    });

    [RelayCommand]
    private Task LoadSnapshotAsync(SnapshotRow? snapshot) => RunBusyAsync("Loading snapshot…", async (ct, _) =>
    {
        if (snapshot is null || !RequireRunning("loaded", out var serial)) return;
        if (!Dialogs.Confirm("Load snapshot",
                $"Load \"{snapshot.Title}\" (saved {snapshot.Info.SavedAt:g})?\n\n" +
                "The device jumps back to that exact moment. Everything that happened since (app data, installed apps, files) is lost, " +
                "unless you save a snapshot of the current state first."))
            return;
        await _snapshots.LoadAsync(serial, snapshot.Info.Name, ct);
        // adb reports "device offline" for a second or two while the restored VM reconnects; wait for it, because the
        // snapshot may have been saved with root on or off.
        for (var i = 0; i < 10 && await _root.GetStateAsync(serial, ct) == RootState.Unknown; i++)
            await Task.Delay(1000, ct);
        await RefreshRootAsync();
    });

    [RelayCommand]
    private Task DeleteSnapshotAsync(SnapshotRow? snapshot) => RunBusyAsync("Deleting snapshot…", async (ct, _) =>
    {
        if (snapshot is null || Selected is null) return;
        var row = Selected;
        if (row.IsOn && row.Serial is null)
        {
            Dialogs.ShowError("The device is still starting. Wait until it's running, or stop it, then delete the snapshot.");
            return;
        }
        var text = snapshot.Info.IsQuickBoot
            ? "Delete the quick-boot state?\n\nThe next launch will be a full (cold) boot. Use this if quick boot misbehaves."
            : $"Delete the snapshot \"{snapshot.Title}\"?\n\nThis can't be undone.";
        if (!Dialogs.Confirm("Delete snapshot", text)) return;
        await _snapshots.DeleteAsync(snapshot.Info, row.IsOn ? row.Serial : null, ct);
        ReloadSnapshots();
    });

    // ── adb root ──

    private async Task RefreshRootAsync()
    {
        var row = Selected;
        if (row is not { CanShell: true })
        {
            RootState = RootState.Unknown;
            RootText = row?.Avd.Image?.SupportsAdbRoot == false
                ? "Not available: Google Play images are production builds, like a real phone."
                : "Launch the device to turn adb root on or off.";
            return;
        }
        RootState state;
        try { state = await _root.GetStateAsync(row.Serial!); }
        catch (Exception ex) { Log.Error("Checking root failed", ex); state = RootState.Unknown; }
        if (Selected != row) return; // selection changed meanwhile
        ApplyRootState(state);
    }

    private void ApplyRootState(RootState state)
    {
        RootState = state;
        RootText = state switch
        {
            RootState.On => "adb is running as root: \"Open shell\" has full access (e.g. /data). Lasts until the device restarts.",
            RootState.Off => "adb is running as the normal shell user.",
            RootState.NotAvailable => "Not available: this is a production (Google Play) build. Android doesn't allow adb root on it.",
            _ => "Couldn't ask the device. Try again in a moment.",
        };
    }

    [RelayCommand]
    private Task ToggleRootAsync() => RunBusyAsync(IsRoot ? "Disabling root…" : "Enabling root…", async (ct, _) =>
    {
        if (Selected is not { CanShell: true } row) return;
        ApplyRootState(await _root.SetAsync(row.Serial!, !IsRoot, ct));
    });
}
