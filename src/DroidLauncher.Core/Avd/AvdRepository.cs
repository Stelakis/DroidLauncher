using System.Management;
using DroidLauncher.Core.Images;
using DroidLauncher.Core.Logging;

namespace DroidLauncher.Core.Avd;

/// <summary>
/// Finds AVDs by reading the AVD home folder directly. That's instant and needs no Java, unlike
/// "avdmanager list avd", which takes seconds. Creating and deleting still go through avdmanager.
/// </summary>
public sealed class AvdRepository
{
    private readonly AppLog _log;
    public AvdRepository(AppLog log) => _log = log;

    /// <summary>
    /// Where AVDs live, in the emulator's own order:
    /// %ANDROID_AVD_HOME%, then %ANDROID_USER_HOME%\avd, then %USERPROFILE%\.android\avd.
    /// </summary>
    public static string AvdHome
    {
        get
        {
            var avdHome = Environment.GetEnvironmentVariable("ANDROID_AVD_HOME");
            if (!string.IsNullOrWhiteSpace(avdHome)) return avdHome;
            var userHome = Environment.GetEnvironmentVariable("ANDROID_USER_HOME");
            if (!string.IsNullOrWhiteSpace(userHome)) return Path.Combine(userHome, "avd");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".android", "avd");
        }
    }

    public IReadOnlyList<AvdInfo> List()
    {
        var home = AvdHome;
        if (!Directory.Exists(home)) return [];

        var list = new List<AvdInfo>();
        foreach (var ini in Directory.EnumerateFiles(home, "*.ini"))
        {
            try
            {
                var name = Path.GetFileNameWithoutExtension(ini);
                var pointer = SystemImageService.ReadProperties(ini);
                var dir = pointer.GetValueOrDefault("path");
                if (dir is null || !Directory.Exists(dir))
                    dir = Path.Combine(home, name + ".avd"); // "path" can be stale if the folder was moved
                if (!Directory.Exists(dir)) continue;

                var config = SystemImageService.ReadProperties(Path.Combine(dir, "config.ini"));
                list.Add(new AvdInfo(name, dir, config.GetValueOrDefault("avd.ini.displayname"), ImageFromConfig(config),
                    config.GetValueOrDefault("hw.device.name")));
            }
            catch (Exception ex)
            {
                _log.Error($"Could not read AVD {ini}", ex);
            }
        }
        return list.OrderBy(a => a.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// image.sysdir.1=system-images\android-36\google_apis\x86_64\  →  the SystemImage it was created from.
    /// </summary>
    internal static SystemImage? ImageFromConfig(IReadOnlyDictionary<string, string> config)
    {
        var sysdir = config.GetValueOrDefault("image.sysdir.1");
        if (sysdir is null) return null;
        var parts = sysdir.Replace('/', '\\').Trim('\\').Split('\\');
        if (parts.Length < 4 || parts[0] != "system-images") return null;
        return new SystemImage(parts[1], parts[2], parts[3], "", "");
    }

    /// <summary>Names of AVDs that are running right now.</summary>
    public IReadOnlySet<string> RunningAvdNames() =>
        RunningAvdProcesses().Select(p => p.AvdName).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Every emulator process on this PC. A running AVD is two processes: emulator.exe (the launcher) and its
    /// child qemu-system-x86_64.exe (the engine that actually runs Android, and holds the guest's RAM).
    /// Both have "-avd NAME" on their command line, which is how we know which AVD they belong to.
    /// WMI (Windows Management Instrumentation) lets us read other processes' command lines.
    /// </summary>
    public IReadOnlyList<AvdProcess> RunningAvdProcesses()
    {
        var list = new List<AvdProcess>();
        try
        {
            using var q = new ManagementObjectSearcher(
                "SELECT ProcessId, CommandLine, WorkingSetSize FROM Win32_Process WHERE Name LIKE 'qemu-system-%' OR Name = 'emulator.exe'");
            foreach (var p in q.Get())
            {
                var cmd = p["CommandLine"] as string;
                var name = cmd is null ? null : ExtractAvdName(cmd);
                if (name is null) continue;
                var pid = Convert.ToInt32(p["ProcessId"]);
                var ws = Convert.ToInt64(p["WorkingSetSize"] ?? 0L);
                list.Add(new AvdProcess(name, pid, (int)(ws / 1024 / 1024)));
            }
        }
        catch (Exception ex)
        {
            _log.Error("Could not list running emulator processes", ex);
        }
        return list;
    }

    internal static string? ExtractAvdName(string commandLine)
    {
        var parts = commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length - 1; i++)
            if (parts[i] == "-avd") return parts[i + 1].Trim('"');
        foreach (var p in parts) // "emulator @NAME" is a shorthand for "-avd NAME"
            if (p.StartsWith('@') && p.Length > 1) return p[1..].Trim('"');
        return null;
    }
}
