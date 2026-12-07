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

    private ProcessOptions Options(bool log)
    {
        var o = _env.CreateOptions("adb");
        o.LogOutput = log;
        return o;
    }
}
