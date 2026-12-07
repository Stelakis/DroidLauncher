using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;

namespace DroidLauncher.Core.Adb;

public enum RootState
{
    /// <summary>Couldn't ask the device (not running, adb not reachable).</summary>
    Unknown,
    /// <summary>adb runs as the normal "shell" user (uid 2000); root is possible.</summary>
    Off,
    /// <summary>adb runs as root (uid 0): "adb shell" has full access, e.g. to /data.</summary>
    On,
    /// <summary>Production build (Google Play images): Android doesn't allow adb root at all.</summary>
    NotAvailable,
}

/// <summary>
/// "adb root" restarts adbd, the adb daemon inside Android, as the root user. Android only allows that on
/// debuggable builds: ro.build.type "userdebug" or "eng". Default and Google APIs emulator images are userdebug;
/// Google Play images are "user" builds (like a real phone), where adbd answers
/// "adbd cannot run as root in production builds".
/// Root lasts until the device reboots or you turn it off again ("adb unroot").
/// </summary>
public sealed class RootService
{
    private readonly AppLog _log;
    private readonly AdbService _adb;

    public RootService(AppLog log, AdbService adb)
    {
        _log = log;
        _adb = adb;
    }

    public async Task<RootState> GetStateAsync(string serial, CancellationToken ct = default)
    {
        var buildType = await _adb.GetPropAsync(serial, "ro.build.type", ct);
        if (buildType is null) return RootState.Unknown;
        if (buildType == "user") return RootState.NotAvailable;
        var uid = await _adb.ShellAsync(serial, ["id", "-u"], ct);
        return uid switch { "0" => RootState.On, null => RootState.Unknown, _ => RootState.Off };
    }

    /// <summary>Turns root on or off and waits (up to 20 s) until adbd has restarted in the new mode.</summary>
    public async Task<RootState> SetAsync(string serial, bool root, CancellationToken ct)
    {
        _log.Info($"{(root ? "Enabling" : "Disabling")} adb root on {serial}…");
        var r = await _adb.SetRootAsync(serial, root, ct);
        if (r.AllOutput.Contains("production builds", StringComparison.OrdinalIgnoreCase))
            throw new DroidLauncherException(
                "This device uses a Google Play system image. Those are production builds, like a real phone, and Android doesn't allow adb root on them.\n\n" +
                "If you need root, create a device with a Default or Google APIs image.", r.AllOutput.Trim());

        // adbd restarts, so the device disappears from adb for a moment. Ask until it answers in the new mode.
        var wanted = root ? RootState.On : RootState.Off;
        var deadline = DateTime.Now.AddSeconds(20);
        var state = RootState.Unknown;
        while (DateTime.Now < deadline)
        {
            await Task.Delay(700, ct);
            state = await GetStateAsync(serial, ct);
            if (state == wanted) break;
        }
        if (state != wanted)
            throw new DroidLauncherException($"adb didn't come back {(root ? "as root" : "without root")} within 20 seconds. Try again, or restart the device.",
                $"adb {(root ? "root" : "unroot")}: {r.AllOutput.Trim()}; state {state}");
        _log.Info($"adb root is now {(root ? "on" : "off")} for {serial}.");
        return state;
    }
}
