using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DroidLauncher.Core.Avd;
using DroidLauncher.Core.Emulator;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Media;

namespace DroidLauncher.App.ViewModels;

public sealed partial class AvdRow
{
    [ObservableProperty] private bool _isRecording;
    /// <summary>"REC 0:12 / 3:00" while recording.</summary>
    [ObservableProperty] private string _recordingText = "";
}

/// <summary>Phase 6: screenshot, screen recording, rename, duplicate, wipe data.</summary>
public sealed partial class DevicesViewModel
{
    private readonly Dictionary<string, ScreenRecording> _recordings = new(StringComparer.OrdinalIgnoreCase);
    private DispatcherTimer? _recordingTimer;

    /// <summary>The last screenshot or video, for the "Show in folder" link.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LastCaptureText))] private string? _lastCapturePath;
    public string? LastCaptureText => LastCapturePath is null ? null : $"Saved {Path.GetFileName(LastCapturePath)}";

    private string CaptureFolder =>
        _settings.Settings.CaptureFolder is { Length: > 0 } folder ? folder : CaptureService.DefaultFolder;

    private AvdRow? RowOf(string avdName) =>
        Avds.FirstOrDefault(r => r.Avd.Name.Equals(avdName, StringComparison.OrdinalIgnoreCase));

    // ───────────── Screenshot / recording ─────────────

    [RelayCommand]
    private Task ScreenshotAsync(AvdRow? row) => RunBusyAsync("Taking a screenshot…", async (ct, _) =>
    {
        row ??= Selected;
        if (row is not { CanShell: true }) return;
        LastCapturePath = await _capture.ScreenshotAsync(row.Serial!, row.Avd.Name, CaptureFolder, ct);
    });

    // Not a "busy" task: the page (and its Stop recording button) must stay usable while recording.
    [RelayCommand]
    private async Task ToggleRecordingAsync(AvdRow? row)
    {
        row ??= Selected;
        if (row is null) return;
        var name = row.Avd.Name;
        if (_recordings.TryGetValue(name, out var running))
        {
            await FinishRecordingAsync(name, running);
            return;
        }
        if (!row.CanShell) return;

        var recording = _capture.StartRecording(row.Serial!, name, CaptureFolder);
        _recordings[name] = recording;
        row.IsRecording = true;
        UpdateRecordingTexts();
        _recordingTimer ??= CreateRecordingTimer();
        _recordingTimer.Start();

        // Ends by itself after 3 minutes (or if the device stops): save what was recorded.
        _ = recording.Ended.ContinueWith(_ => System.Windows.Application.Current?.Dispatcher.BeginInvoke(
            async () => await FinishRecordingAsync(name, recording)));
    }

    private async Task FinishRecordingAsync(string avdName, ScreenRecording recording)
    {
        // Called by the button and by the "ended" callback: whoever comes first does the work.
        if (!_recordings.TryGetValue(avdName, out var current) || current != recording) return;
        _recordings.Remove(avdName);
        if (RowOf(avdName) is { } row) row.RecordingText = "Saving video…";
        try
        {
            LastCapturePath = await _capture.FinishRecordingAsync(recording, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.Error($"Finishing the recording of {avdName} failed", ex);
            Dialogs.ShowError(ErrorTranslator.ToUserMessage(ex));
        }
        finally
        {
            if (RowOf(avdName) is { } r) { r.IsRecording = false; r.RecordingText = ""; }
            if (_recordings.Count == 0) _recordingTimer?.Stop();
        }
    }

    private DispatcherTimer CreateRecordingTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => UpdateRecordingTexts();
        return timer;
    }

    private void UpdateRecordingTexts()
    {
        var max = CaptureService.MaxRecording;
        foreach (var (name, rec) in _recordings)
            if (RowOf(name) is { } row)
            {
                row.IsRecording = true;
                row.RecordingText = $"REC {rec.Elapsed:m\\:ss} / {max:m\\:ss}";
            }
    }

    [RelayCommand]
    private void ShowLastCapture()
    {
        if (LastCapturePath is null || !File.Exists(LastCapturePath)) { OpenCaptureFolder(); return; }
        // explorer /select,"file" opens the folder with the file highlighted.
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{LastCapturePath}\"") { UseShellExecute = false });
    }

    [RelayCommand]
    private void OpenCaptureFolder()
    {
        Directory.CreateDirectory(CaptureFolder);
        Process.Start(new ProcessStartInfo { FileName = CaptureFolder, UseShellExecute = true });
    }

    // ───────────── Rename / duplicate / wipe ─────────────

    [RelayCommand]
    private void Rename()
    {
        if (Selected is not { } row) return;
        var name = Dialogs.AskText("Rename virtual device",
            $"New name for \"{row.Title}\":\n\nThis is the name shown in DroidLauncher and the emulator's window title. " +
            $"The device's ID (\"{row.Avd.Name}\") and its folder stay the same, so its snapshots keep working." +
            (row.IsOn ? "\n\nThe open emulator window shows the new name after the next launch." : ""),
            row.Title, AvdManagerService.ValidateDisplayName);
        if (name is null || name == row.Title) return;
        try
        {
            _avdManager.Rename(row.Avd, name);
            ReloadList(row.Avd.Name);
        }
        catch (Exception ex)
        {
            Log.Error($"Renaming {row.Avd.Name} failed", ex);
            Dialogs.ShowError(ErrorTranslator.ToUserMessage(ex));
        }
    }

    [RelayCommand]
    private Task DuplicateAsync() => RunBusyAsync("Duplicating virtual device…", async (ct, progress) =>
    {
        if (Selected is not { } row) return;
        if (row.IsOn) { Dialogs.ShowError($"\"{row.Title}\" is running. Stop it first, then duplicate it."); return; }

        var suggestion = $"{row.Avd.Name}_copy";
        for (var i = 2; _avdManager.ValidateName(suggestion) is not null && i < 100; i++) suggestion = $"{row.Avd.Name}_copy{i}";
        var name = Dialogs.AskText("Duplicate virtual device",
            $"Name (ID) of the copy of \"{row.Title}\":\n\nThe copy gets the same settings, apps and data, and starts with a cold boot. " +
            "Snapshots aren't copied (they're tied to the original's folder). Letters, digits, '.', '_' and '-' only.",
            suggestion, _avdManager.ValidateName);
        if (name is null) return;

        var copy = await _avdManager.DuplicateAsync(row.Avd, name, progress, ct);
        ReloadList(copy.Name);
    });

    [RelayCommand]
    private void WipeData()
    {
        if (Selected is not { } row) return;
        if (row.IsOn) { Dialogs.ShowError($"\"{row.Title}\" is running. Stop it first, then wipe it."); return; }
        var snapshots = Core.Snapshots.SnapshotService.List(row.Avd).Count;
        if (!Dialogs.Confirm("Wipe data",
                $"Reset \"{row.Title}\" to factory state?\n\n" +
                "Everything inside Android is deleted: installed apps, accounts, settings, photos and downloads" +
                (snapshots > 0 ? $", plus its {snapshots} snapshot(s), since they belong to the old data" : "") +
                ". The device's hardware settings (RAM, screen, …) are kept.\n\n" +
                "This can't be undone. The device then starts with a full boot (a minute or two)."))
            return;
        try
        {
            _avdManager.PrepareWipe(row.Avd);
            ReloadSnapshots();
            Start(row, BootMode.WipeData);
        }
        catch (Exception ex)
        {
            Log.Error($"Wiping {row.Avd.Name} failed", ex);
            Dialogs.ShowError(ErrorTranslator.ToUserMessage(ex));
        }
    }
}
