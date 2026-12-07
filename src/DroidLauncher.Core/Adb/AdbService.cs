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
