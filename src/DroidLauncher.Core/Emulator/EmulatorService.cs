using System.Collections.Concurrent;
using DroidLauncher.Core.Adb;
using DroidLauncher.Core.Avd;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Processes;
using DroidLauncher.Core.Sdk;
using DroidLauncher.Core.Settings;

namespace DroidLauncher.Core.Emulator;

/// <summary>
/// Starts the official emulator.exe for an AVD and follows its boot.
///
///  1. pick a free console port P              → adb serial "emulator-P"
///  2. start  emulator.exe -avd NAME -port P   (its output streams into the log)
///  3. every 2 s ask adb: getprop sys.boot_completed
///       no answer yet → "Starting emulator…"   (window/engine still coming up)
///       empty answer  → "Booting Android…"     (adb connected, Android not ready)
///       "1"           → "Running"
///  4. if emulator.exe exits before that, its last output is turned into a friendly error.
/// </summary>
public sealed class EmulatorService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SlowBootHint = TimeSpan.FromMinutes(4);

    private readonly AppLog _log;
    private readonly ProcessRunner _runner;
    private readonly SdkEnvironment _env;
    private readonly AvdRepository _repo;
    private readonly AdbService _adb;
    private readonly ConcurrentDictionary<string, EmulatorSession> _sessions = new(StringComparer.OrdinalIgnoreCase);

    private readonly SettingsStore? _settings;

    public EmulatorService(AppLog log, ProcessRunner runner, SdkEnvironment env, AvdRepository repo, AdbService adb, SettingsStore? settings = null)
    {
        _settings = settings;
        _log = log;
        _runner = runner;
        _env = env;
        _repo = repo;
        _adb = adb;
    }

    /// <summary>Raised (on a background thread) when any session changes state.</summary>
    public event Action<EmulatorSession>? SessionChanged;

    public EmulatorSession? GetSession(string avdName) => _sessions.GetValueOrDefault(avdName);

    /// <summary>Starts the emulator and returns at once; follow progress through <see cref="SessionChanged"/>.</summary>
    public EmulatorSession Launch(AvdInfo avd, BootMode mode = BootMode.Quick)
    {
        if (GetSession(avd.Name) is { IsActive: true })
            throw new DroidLauncherException($"\"{avd.Title}\" is already starting or running.");
        if (_repo.RunningAvdNames().Contains(avd.Name))
            throw new DroidLauncherException($"\"{avd.Title}\" is already running in an emulator window.");
        CheckSystemImage(avd);

        var reserved = _sessions.Values.Where(s => s.IsActive).Select(s => s.ConsolePort);
        var port = EmulatorPorts.FindFree(EmulatorPorts.ListeningPorts(), reserved);
        var session = new EmulatorSession(avd.Name, avd.Directory, port);
        session.Changed += s => SessionChanged?.Invoke(s);

        var args = BuildArgs(avd.Name, port, mode);
        var options = _env.CreateOptions("emulator");
        options.OnLine = session.AddOutput;

        if (_settings is not null) EmulatorWindowTheme.ApplyBeforeLaunch(EmulatorWindowTheme.Parse(_settings.Settings.EmulatorTheme), _log);

        var modeText = mode switch { BootMode.Cold => "cold boot", BootMode.WipeData => "wipe data + cold boot", _ => "quick boot" };
        _log.Info($"Launching \"{avd.Title}\" ({modeText}) on port {port}, adb serial {session.Serial}");
        session.Process = _runner.StartDetached(_env.EmulatorPath, args, options);
        _sessions[avd.Name] = session;
        SessionChanged?.Invoke(session);

        _ = FollowAsync(session);
        return session;
    }

    /// <summary>
    ///   -avd NAME          which virtual device
    ///   -port P            console port P, adb port P+1 (so we know the serial in advance)
    ///   -no-metrics        don't send usage statistics to Google
    ///   -no-snapshot-load  (cold boot only) ignore the saved "quickboot" state and start Android from scratch.
    ///                      The state is still saved on exit, so the next quick boot is fast again.
    ///   -wipe-data         (wipe only) reset the user data partition to the system image's factory state:
    ///                      all apps, accounts and files are removed. Implies a full boot.
    /// Everything else (RAM, cores, GPU mode, …) comes from the AVD's config.ini.
    /// </summary>
    internal static string[] BuildArgs(string avdName, int port, BootMode mode)
    {
        var args = new List<string> { "-avd", avdName, "-port", port.ToString(), "-no-metrics" };
        if (mode == BootMode.Cold) args.Add("-no-snapshot-load");
        if (mode == BootMode.WipeData) args.Add("-wipe-data");
        return [.. args];
    }

    private void CheckSystemImage(AvdInfo avd)
    {
        if (avd.Image is null || _env.Sdk is null) return;
        var dir = Path.Combine(_env.Sdk.Root, "system-images", avd.Image.Platform, avd.Image.Tag, avd.Image.Abi);
        if (!Directory.Exists(dir))
            throw new DroidLauncherException(
                $"The system image of \"{avd.Title}\" ({avd.Image.Api.FriendlyName}, {avd.Image.VariantName}) is not installed. Install it on the System images page.",
                $"Missing {dir}");
    }

    private async Task FollowAsync(EmulatorSession session)
    {
        var process = session.Process!;
        try
        {
            await _adb.StartServerAsync();
            var slowHintShown = false;

            while (!process.HasExited)
            {
                var booted = await _adb.GetPropAsync(session.Serial, "sys.boot_completed");
                if (booted == "1")
                {
                    var took = DateTime.Now - session.StartedAt;
                    _log.Info($"\"{session.AvdName}\" finished booting in {took.TotalSeconds:0} s ({session.Serial})");
                    session.Set(EmulatorState.Running, "Running");
                    break;
                }
                if (booted is not null && session.State == EmulatorState.Starting) session.Set(EmulatorState.Booting, "Booting Android…");

                // Still no answer from Android at all? Say so in the UI, with the usual fix.
                var hint = StuckHint(session.State, DateTime.Now - session.StartedAt, session.RecentOutput());
                if (hint is not null && !session.StopRequested)
                {
                    session.Set(session.State, hint);
                    if (!slowHintShown)
                    {
                        slowHintShown = true;
                        _log.Warn($"\"{session.AvdName}\": {hint}");
                    }
                }
                await Task.Delay(PollInterval);
            }

            await process.WaitForExitAsync();
            await Task.Delay(300); // let the last output lines arrive
            var code = SafeExitCode(process);

            // The emulator saves its quick-boot state whenever it exits. If Android never finished booting,
            // that state is a half-started (or half-written) machine, and the next quick boot can hang on it.
            if (!session.HasBooted) DiscardUnfinishedQuickBoot(session);

            if (session.StopRequested)
            {
                _log.Info($"\"{session.AvdName}\" stopped.");
                session.Set(EmulatorState.Stopped, "Stopped");
            }
            else if (session.State == EmulatorState.Running)
            {
                _log.Info($"\"{session.AvdName}\" was closed (emulator exit code {code}).");
                session.Set(EmulatorState.Stopped, "Stopped");
            }
            else
            {
                var message = EmulatorErrorTranslator.Translate(session.RecentOutput(), code);
                _log.Warn($"\"{session.AvdName}\" quit while starting (exit code {code}).");
                session.Set(EmulatorState.Failed, "Failed to start", message);
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Lost track of emulator \"{session.AvdName}\"", ex);
            session.Set(EmulatorState.Failed, "Unknown", ErrorTranslator.ToUserMessage(ex));
        }
        finally
        {
            process.Dispose();
        }
    }

    /// <summary>
    /// Status text for a boot that seems stuck, or null. "Starting" means adb hasn't been able to talk to Android
    /// at all yet: a new device usually gets past that within a minute, a quick boot within seconds.
    /// </summary>
    internal static string? StuckHint(EmulatorState state, TimeSpan elapsed, IReadOnlyList<string> recentOutput)
    {
        if (state != EmulatorState.Starting) return elapsed > SlowBootHint
            ? "Still booting… (unusually slow; if it never finishes: Stop, then Cold boot)"
            : null;
        var snapshotFailed = recentOutput.Any(l => l.Contains("Failed to load snapshot", StringComparison.OrdinalIgnoreCase));
        if (snapshotFailed && elapsed > TimeSpan.FromSeconds(90))
            return "Not responding: its saved quick-boot state could not be loaded. Stop it, then use Cold boot.";
        if (elapsed > TimeSpan.FromMinutes(3))
            return "Not responding yet. If nothing happens in the emulator window: Stop, then Cold boot.";
        return null;
    }

    private void DiscardUnfinishedQuickBoot(EmulatorSession session)
    {
        var dir = Path.Combine(session.AvdDirectory, "snapshots", "default_boot");
        if (!SnapshotWrittenSince(dir, session.StartedAt)) return; // an older, good save: keep it

        // The engine may hold the files for a moment after it exited.
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            try
            {
                Directory.Delete(dir, recursive: true);
                _log.Info($"Deleted the quick-boot state of \"{session.AvdName}\": it was saved before Android had finished booting. " +
                          "The next launch will be a full (cold) boot.");
                return;
            }
            catch (IOException) when (attempt < 5) { Thread.Sleep(500); }
            catch (UnauthorizedAccessException) when (attempt < 5) { Thread.Sleep(500); }
            catch (Exception ex)
            {
                _log.Warn($"Could not delete the unfinished quick-boot state in {dir}: {ex.Message}. Use Cold boot next time.");
                return;
            }
        }
    }

    /// <summary>True if the quick-boot snapshot folder exists and any file in it changed at or after <paramref name="since"/>.</summary>
    internal static bool SnapshotWrittenSince(string snapshotDir, DateTime since)
    {
        if (!Directory.Exists(snapshotDir)) return false;
        var latest = Directory.EnumerateFiles(snapshotDir).Select(File.GetLastWriteTime).DefaultIfEmpty(DateTime.MinValue).Max();
        return latest >= since.AddSeconds(-2); // small margin for file-system timestamp precision
    }

    // ───────────── Running emulators (Phase 3) ─────────────

    private readonly ConcurrentDictionary<string, string> _serialCache = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastDiscovery = DateTime.MinValue;
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Every emulator running on this PC, including ones started by Android Studio, the command line,
    /// or an earlier DroidLauncher session. Processes come from WMI; adb serials from our own sessions,
    /// or for the others from "adb devices" + "adb emu avd name".
    /// </summary>
    public async Task<IReadOnlyList<RunningEmulator>> GetRunningAsync(CancellationToken ct = default)
    {
        var procs = await Task.Run(_repo.RunningAvdProcesses, ct);
        var groups = procs.GroupBy(p => p.AvdName, StringComparer.OrdinalIgnoreCase).ToList();

        var running = groups.Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var stale in _serialCache.Keys.Where(k => !running.Contains(k)).ToList()) _serialCache.TryRemove(stale, out _);
        if (running.Any(n => SerialOf(n) is null)) await DiscoverSerialsAsync(force: false, ct);

        return groups.Select(g => new RunningEmulator(
            g.Key, SerialOf(g.Key), g.Sum(p => p.MemoryMb), g.Select(p => p.ProcessId).ToList(),
            GetSession(g.Key) is { IsActive: true } s ? s : null)).ToList();
    }

    private string? SerialOf(string avdName) =>
        GetSession(avdName) is { IsActive: true } s ? s.Serial : _serialCache.GetValueOrDefault(avdName);

    private async Task DiscoverSerialsAsync(bool force, CancellationToken ct)
    {
        // Throttled: the Devices page refreshes every few seconds and adb calls take ~50 ms each.
        if (_env.Sdk?.Adb is null || (!force && DateTime.Now - _lastDiscovery < TimeSpan.FromSeconds(10))) return;
        _lastDiscovery = DateTime.Now;
        try
        {
            foreach (var (serial, _) in await _adb.DevicesAsync(ct))
            {
                if (!serial.StartsWith("emulator-", StringComparison.Ordinal) || _serialCache.Values.Contains(serial)) continue;
                var name = await _adb.EmuAvdNameAsync(serial, ct);
                if (name is not null) _serialCache[name] = serial;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Write(LogLevel.Debug, "app", $"adb discovery failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Stops an emulator cleanly ("adb emu kill", which saves the quick-boot state first), then waits
    /// for its processes to exit. Returns false if it didn't stop in time; the caller can then offer <see cref="ForceStop"/>.
    /// </summary>
    public async Task<bool> StopAsync(string avdName, CancellationToken ct = default)
    {
        var session = GetSession(avdName) is { IsActive: true } s ? s : null;
        if (session is not null) session.StopRequested = true;

        // Still starting: adb can't reach it yet and there's no state worth saving, so just end it.
        if (session?.State == EmulatorState.Starting)
        {
            ForceStop(avdName);
            return true;
        }

        var serial = SerialOf(avdName);
        if (serial is null)
        {
            await DiscoverSerialsAsync(force: true, ct);
            serial = SerialOf(avdName);
        }
        if (serial is null)
        {
            _log.Warn($"Can't reach \"{avdName}\" through adb, so it can't be stopped cleanly.");
            return false;
        }

        _log.Info($"Stopping \"{avdName}\" ({serial}); the emulator saves its state first, this can take a few seconds…");
        session?.Set(session.State, "Stopping…");
        await _adb.EmuKillAsync(serial, ct);

        var deadline = DateTime.Now + StopTimeout;
        while (DateTime.Now < deadline)
        {
            await Task.Delay(500, ct);
            if (!_repo.RunningAvdNames().Contains(avdName)) return true;
        }
        _log.Warn($"\"{avdName}\" did not stop within {StopTimeout.TotalSeconds:0} s.");
        return false;
    }

    /// <summary>Ends the emulator's processes immediately, like Task Manager's "End task". Unsaved state is lost.</summary>
    public void ForceStop(string avdName)
    {
        if (GetSession(avdName) is { } s) s.StopRequested = true;
        foreach (var p in _repo.RunningAvdProcesses().Where(p => p.AvdName.Equals(avdName, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                using var proc = System.Diagnostics.Process.GetProcessById(p.ProcessId);
                proc.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { /* already gone */ }
        }
        _log.Warn($"Force-stopped \"{avdName}\".");
    }

    /// <summary>
    /// Opens an interactive "adb shell" (a Linux command line inside Android) in its own console window.
    /// The window stays open with "pause" only if adb fails, so you can read the error.
    /// </summary>
    public void OpenShell(string avdName, string serial)
    {
        var adb = ProcessRunner.QuoteForCmd(_env.AdbPath);
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = $"/d /s /c \"title adb shell - {avdName} ({serial}) & {adb} -s {serial} shell || pause\"",
            UseShellExecute = false,
            CreateNoWindow = false, // a console program started from a window app gets its own console window
        };
        _log.Info($"Opening adb shell for \"{avdName}\" ({serial})");
        System.Diagnostics.Process.Start(psi)?.Dispose();
    }

    private static int? SafeExitCode(System.Diagnostics.Process p)
    {
        try { return p.ExitCode; } catch { return null; }
    }
}
