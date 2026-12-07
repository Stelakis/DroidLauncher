using DroidLauncher.Core.Adb;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Sdk;

namespace DroidLauncher.Core.Apps;

public sealed record InstallOutcome(InstallJob Job, InstallFailure? Failure)
{
    public bool Success => Failure is null;
}

/// <summary>Installs <see cref="InstallJob"/>s on a running emulator through adb.</summary>
public sealed class AppInstaller
{
    private readonly AppLog _log;
    private readonly AdbService _adb;

    public AppInstaller(AppLog log, AdbService adb)
    {
        _log = log;
        _adb = adb;
    }

    /// <summary>A private temp folder for unpacking .xapk files; delete it with <see cref="Cleanup"/>.</summary>
    public static string NewTempFolder() =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "DroidLauncher", "install-" + Guid.NewGuid().ToString("N")[..8])).FullName;

    public void Cleanup(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception ex) { _log.Warn($"Could not delete temp folder {folder}: {ex.Message}"); }
    }

    public async Task<InstallOutcome> InstallAsync(string serial, InstallJob job, InstallRetry retry,
        IProgress<OperationProgress> progress, CancellationToken ct)
    {
        // -r: replace (update) the app if it's already installed, keeping its data.
        var flags = new List<string> { "-r" };
        switch (retry)
        {
            case InstallRetry.AllowDowngrade: flags.Add("-d"); break;
            case InstallRetry.AllowTestOnly: flags.Add("-t"); break;
            case InstallRetry.BypassLowTargetSdk: flags.Add("--bypass-low-target-sdk-block"); break;
        }

        var apks = job.Apks;
        if (job.IsSplit)
        {
            var abis = (await _adb.GetPropAsync(serial, "ro.product.cpu.abilist", ct) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
            apks = InstallPlanner.SelectSplitsForDevice(job.Apks, abis);
            if (apks.Count != job.Apks.Count)
                _log.Info($"Device CPU types: {string.Join(", ", abis)}. Skipping split(s) for other CPUs: " +
                          string.Join(", ", job.Apks.Except(apks).Select(Path.GetFileName)));
        }

        var size = apks.Sum(a => new FileInfo(a).Length);
        progress.Report(new(null, $"Installing {job.Title} ({size / 1024.0 / 1024:0.#} MB{(apks.Count > 1 ? $", {apks.Count} parts" : "")})…"));
        _log.Info($"Installing {job.Title} on {serial}: {string.Join(", ", apks.Select(Path.GetFileName))}");

        var r = await _adb.InstallAsync(serial, apks, flags, ct);
        if (!r.Success || !r.AllOutput.Contains("Success", StringComparison.Ordinal))
        {
            var failure = InstallErrors.Parse(r.AllOutput);
            if (failure.Code == "INSTALL_FAILED_NO_MATCHING_ABIS")
            {
                // Say exactly which CPU types the app has and which the device can run.
                var appAbis = InstallPlanner.NativeAbisOf(apks);
                var deviceAbis = (await _adb.GetPropAsync(serial, "ro.product.cpu.abilist", ct) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
                _log.Info($"App native code: {(appAbis.Count > 0 ? string.Join(", ", appAbis) : "none found")}; device runs: {string.Join(", ", deviceAbis)}");
                failure = failure with { UserMessage = InstallErrors.NoMatchingAbis(appAbis, deviceAbis) };
            }
            _log.Warn($"Install of {job.Title} failed: {failure.Code}");
            return new InstallOutcome(job, failure);
        }

        // Expansion files (.obb) go to /sdcard/Android/obb/<package>/, where the game looks for them.
        for (int i = 0; i < job.Obbs.Count; i++)
        {
            var obb = job.Obbs[i];
            var label = $"Copying game data {Path.GetFileName(obb.LocalPath)} ({i + 1}/{job.Obbs.Count})";
            progress.Report(new(0, label + "…"));
            var push = await _adb.PushAsync(serial, obb.LocalPath, obb.RemotePath, pct => progress.Report(new(pct / 100.0, $"{label}: {pct}%")), ct);
            if (!push.Success)
            {
                _log.Warn($"adb push failed: {push.AllOutput.Trim()}");
                return new InstallOutcome(job, new InstallFailure("OBB_PUSH_FAILED",
                    $"The app was installed, but copying its game data ({Path.GetFileName(obb.LocalPath)}) failed. Check the device's free storage.",
                    InstallRetry.None, job.PackageName, null));
            }
            _log.Info($"Copied {Path.GetFileName(obb.LocalPath)} to {obb.RemotePath}");
        }

        _log.Info($"Installed {job.Title} on {serial}");
        return new InstallOutcome(job, null);
    }

    public async Task<bool> UninstallAsync(string serial, string package, CancellationToken ct)
    {
        var r = await _adb.UninstallAsync(serial, package, ct);
        return r.Success && r.AllOutput.Contains("Success", StringComparison.Ordinal);
    }
}
