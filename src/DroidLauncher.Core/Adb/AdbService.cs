using DroidLauncher.Core.Processes;
using DroidLauncher.Core.Sdk;

namespace DroidLauncher.Core.Adb;

/// <summary>
/// Thin wrapper around adb.exe (Android Debug Bridge).
///
/// adb works as client + server: the first adb command starts a background "adb server" process
/// (TCP port 5037) that keeps track of all connected devices. Every emulator registers itself with that
/// server under the serial "emulator-&lt;console port&gt;", e.g. emulator-5554.
/// </summary>
public sealed class AdbService
{
    private readonly ProcessRunner _runner;
    private readonly SdkEnvironment _env;

    public AdbService(ProcessRunner runner, SdkEnvironment env)
    {
        _runner = runner;
        _env = env;
    }

    public async Task StartServerAsync(CancellationToken ct = default)
    {
        await _runner.RunAsync(_env.AdbPath, ["start-server"], Options(log: true), ct);
    }

    /// <summary>
    /// Reads one system property, e.g. sys.boot_completed. Returns null when the device isn't reachable
    /// yet (adb answers "device not found" or "device offline" while the emulator is still starting).
    /// </summary>
    public async Task<string?> GetPropAsync(string serial, string property, CancellationToken ct = default)
    {
        var r = await _runner.RunAsync(_env.AdbPath, ["-s", serial, "shell", "getprop", property], Options(log: false), ct);
        return r.Success ? r.StdOut.Trim() : null;
    }

    /// <summary>adb devices → (serial, state) pairs. State is "device" (ready), "offline", "unauthorized", …</summary>
    public async Task<IReadOnlyList<(string Serial, string State)>> DevicesAsync(CancellationToken ct = default)
    {
        var r = await _runner.RunAsync(_env.AdbPath, ["devices"], Options(log: false), ct);
        return ParseDevices(r.StdOut);
    }

    /// <summary>
    /// "adb emu …" sends a command to the emulator's console port (the even port, e.g. 5554).
    /// adb handles the console's login token for us. "avd name" returns the AVD's name, followed by "OK".
    /// </summary>
    public async Task<string?> EmuAvdNameAsync(string serial, CancellationToken ct = default)
    {
        var r = await _runner.RunAsync(_env.AdbPath, ["-s", serial, "emu", "avd", "name"], Options(log: false), ct);
        return r.Success ? ParseEmuAvdName(r.StdOut) : null;
    }

    /// <summary>
    /// "adb emu kill" asks the emulator to shut down cleanly, like closing its window:
    /// it saves the quick-boot state first, so the next Launch is fast.
    /// </summary>
    public async Task<bool> EmuKillAsync(string serial, CancellationToken ct = default)
    {
        var r = await _runner.RunAsync(_env.AdbPath, ["-s", serial, "emu", "kill"], Options(log: true), ct);
        return r.Success;
    }

    /// <summary>
    /// adb install [flags] app.apk                 one APK
    /// adb install-multiple [flags] a.apk b.apk …   several APKs that form one app (split APK), installed atomically
    /// adb copies ("streams") the files to the device and Android's PackageManager installs them.
    /// </summary>
    public Task<ProcessResult> InstallAsync(string serial, IReadOnlyList<string> apks, IEnumerable<string> flags, CancellationToken ct = default)
    {
        var args = new List<string> { "-s", serial, apks.Count > 1 ? "install-multiple" : "install" };
        args.AddRange(flags);
        args.AddRange(apks);
        return _runner.RunAsync(_env.AdbPath, args, Options(log: true), ct);
    }

    /// <summary>adb push LOCAL REMOTE: copies a file to the device. <paramref name="onPercent"/> gets adb's "[ 42%]" progress.</summary>
    public Task<ProcessResult> PushAsync(string serial, string local, string remote, Action<int>? onPercent, CancellationToken ct = default)
    {
        var o = Options(log: false); // progress lines would flood the log
        o.OnLine = line =>
        {
            var m = System.Text.RegularExpressions.Regex.Match(line, @"\[\s*(\d+)%\]");
            if (m.Success) onPercent?.Invoke(int.Parse(m.Groups[1].Value));
        };
        return _runner.RunAsync(_env.AdbPath, ["-s", serial, "push", local, remote], o, ct);
    }

    /// <summary>adb pull REMOTE LOCAL: copies a file from the device to this PC.</summary>
    public Task<ProcessResult> PullAsync(string serial, string remote, string local, CancellationToken ct = default) =>
        _runner.RunAsync(_env.AdbPath, ["-s", serial, "pull", remote, local], Options(log: false), ct);

    /// <summary>Runs "adb -s SERIAL ARGS…" as-is (for long-running commands such as screenrecord).</summary>
    public Task<ProcessResult> RunAsync(string serial, IEnumerable<string> args, CancellationToken ct = default) =>
        _runner.RunAsync(_env.AdbPath, ["-s", serial, .. args], Options(log: true), ct);

    public Task<ProcessResult> UninstallAsync(string serial, string package, CancellationToken ct = default) =>
        _runner.RunAsync(_env.AdbPath, ["-s", serial, "uninstall", package], Options(log: true), ct);

    /// <summary>
    /// Sends an emulator console command ("adb emu …"). The console answers "OK" or "KO: reason", and
    /// adb exits with 0 either way, so the text decides. Returns null on success, otherwise the reason.
    /// </summary>
    public async Task<string?> EmuCommandAsync(string serial, IEnumerable<string> command, CancellationToken ct = default)
    {
        var r = await _runner.RunAsync(_env.AdbPath, ["-s", serial, "emu", .. command], Options(log: true), ct);
        return ParseConsoleReply(r.AllOutput, r.ExitCode);
    }

    internal static string? ParseConsoleReply(string output, int exitCode)
    {
        var lines = output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var ko = lines.Where(l => l.StartsWith("KO", StringComparison.Ordinal)).Select(l => l[2..].TrimStart(':', ' ')).ToList();
        if (ko.Count > 0) return string.Join(" ", ko.Distinct());
        if (exitCode != 0) return lines.LastOrDefault() ?? $"adb exited with code {exitCode}";
        return lines.Contains("OK") ? null : (lines.LastOrDefault() ?? "no answer from the emulator console");
    }

    /// <summary>adb shell COMMAND…; returns trimmed stdout, or null if adb failed.</summary>
    public async Task<string?> ShellAsync(string serial, IEnumerable<string> command, CancellationToken ct = default)
    {
        var r = await _runner.RunAsync(_env.AdbPath, ["-s", serial, "shell", .. command], Options(log: false), ct);
        return r.Success ? r.StdOut.Trim() : null;
    }

    /// <summary>"adb root" / "adb unroot": restart the adb daemon on the device with or without root rights.</summary>
    public Task<ProcessResult> SetRootAsync(string serial, bool root, CancellationToken ct = default) =>
        _runner.RunAsync(_env.AdbPath, ["-s", serial, root ? "root" : "unroot"], Options(log: true), ct);

    internal static IReadOnlyList<(string Serial, string State)> ParseDevices(string output)
    {
        var list = new List<(string, string)>();
        foreach (var raw in output.Split('\n'))
        {
            var parts = raw.Trim().Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2) list.Add((parts[0].Trim(), parts[1].Trim()));
        }
        return list;
    }

    internal static string? ParseEmuAvdName(string output) =>
        output.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && l != "OK" && !l.StartsWith("KO", StringComparison.Ordinal));

    private ProcessOptions Options(bool log)
    {
        var o = _env.CreateOptions("adb");
        o.LogOutput = log;
        return o;
    }
}
