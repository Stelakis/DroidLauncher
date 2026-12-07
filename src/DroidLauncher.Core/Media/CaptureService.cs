using DroidLauncher.Core.Adb;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Processes;

namespace DroidLauncher.Core.Media;

/// <summary>A screen recording in progress on one device.</summary>
public sealed class ScreenRecording
{
    internal ScreenRecording(string serial, string avdName, string remotePath, string localPath, Task<ProcessResult> process)
    {
        Serial = serial;
        AvdName = avdName;
        RemotePath = remotePath;
        LocalPath = localPath;
        Process = process;
    }

    public string Serial { get; }
    public string AvdName { get; }
    public DateTime StartedAt { get; } = DateTime.Now;
    internal string RemotePath { get; }
    public string LocalPath { get; }
    internal Task<ProcessResult> Process { get; }
    /// <summary>Completes when screenrecord ends: stopped by us, the time limit, or the device going away.</summary>
    public Task Ended => Process;
    public TimeSpan Elapsed => DateTime.Now - StartedAt;
}

/// <summary>
/// Screenshots and screen recordings, made by Android itself (so they show exactly what the device shows):
///   screenshot:  adb shell screencap -p /sdcard/x.png   → adb pull → delete on the device
///   recording:   adb shell screenrecord /sdcard/x.mp4   (runs until stopped, at most 3 minutes)
///                stop: adb shell pkill -INT screenrecord. SIGINT is like Ctrl+C: screenrecord finishes the MP4
///                file properly (writes its index). Killing adb on the PC instead would leave a broken video.
/// </summary>
public sealed class CaptureService
{
    /// <summary>screenrecord's own maximum.</summary>
    public static readonly TimeSpan MaxRecording = TimeSpan.FromMinutes(3);

    private readonly AppLog _log;
    private readonly AdbService _adb;

    public CaptureService(AppLog log, AdbService adb)
    {
        _log = log;
        _adb = adb;
    }

    /// <summary>Default folder: Pictures\DroidLauncher.</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "DroidLauncher");

    /// <summary>"Pixel_7_API_36_20261208_153012.png"; a "_2" suffix if that file exists already.</summary>
    public static string NewFilePath(string folder, string avdName, string extension, DateTime when)
    {
        var stem = $"{avdName}_{when:yyyyMMdd_HHmmss}";
        var path = Path.Combine(folder, stem + extension);
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{stem}_{i}{extension}");
        return path;
    }

    public async Task<string> ScreenshotAsync(string serial, string avdName, string folder, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var local = NewFilePath(folder, avdName, ".png", DateTime.Now);
        const string remote = "/sdcard/droidlauncher_screenshot.png";

        var shot = await _adb.RunAsync(serial, ["shell", "screencap", "-p", remote], ct);
        if (!shot.Success) throw new DroidLauncherException("Android couldn't take the screenshot. See the log for details.", $"screencap exit {shot.ExitCode}");
        await PullAndCleanUpAsync(serial, remote, local, "screenshot", ct);
        _log.Info($"Screenshot saved: {local}");
        return local;
    }

    public ScreenRecording StartRecording(string serial, string avdName, string folder)
    {
        Directory.CreateDirectory(folder);
        var local = NewFilePath(folder, avdName, ".mp4", DateTime.Now);
        var remote = $"/sdcard/droidlauncher_{DateTime.Now:HHmmss}.mp4";
        // Not awaited: it runs until stopped. CancellationToken.None, because cancelling would kill adb (broken file).
        var process = _adb.RunAsync(serial, ["shell", "screenrecord", "--time-limit", ((int)MaxRecording.TotalSeconds).ToString(), remote], CancellationToken.None);
        _log.Info($"Recording the screen of {avdName} (at most {MaxRecording.TotalMinutes:0} minutes)…");
        return new ScreenRecording(serial, avdName, remote, local, process);
    }

    /// <summary>Stops the recording (if it's still running) and copies the video to the PC. Returns its path.</summary>
    public async Task<string> FinishRecordingAsync(ScreenRecording recording, CancellationToken ct)
    {
        if (!recording.Process.IsCompleted)
        {
            await _adb.ShellAsync(recording.Serial, ["pkill", "-INT", "screenrecord"], ct);
            await Task.WhenAny(recording.Process, Task.Delay(TimeSpan.FromSeconds(15), ct));
        }
        await Task.Delay(500, ct); // let the file be closed on the device
        await PullAndCleanUpAsync(recording.Serial, recording.RemotePath, recording.LocalPath, "recording", ct);
        _log.Info($"Recording saved: {recording.LocalPath} ({recording.Elapsed.TotalSeconds:0} s)");
        return recording.LocalPath;
    }

    private async Task PullAndCleanUpAsync(string serial, string remote, string local, string what, CancellationToken ct)
    {
        var pull = await _adb.PullAsync(serial, remote, local, ct);
        await _adb.ShellAsync(serial, ["rm", "-f", remote], CancellationToken.None);
        if (!pull.Success || !File.Exists(local) || new FileInfo(local).Length == 0)
        {
            _log.Error($"adb pull {remote} failed:{Environment.NewLine}{pull.AllOutput}");
            throw new DroidLauncherException($"The {what} couldn't be copied from the device. Is it still running?", $"pull exit {pull.ExitCode}");
        }
    }
}
