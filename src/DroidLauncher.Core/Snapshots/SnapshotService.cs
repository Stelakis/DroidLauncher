using System.Text.RegularExpressions;
using DroidLauncher.Core.Adb;
using DroidLauncher.Core.Avd;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;

namespace DroidLauncher.Core.Snapshots;

/// <summary>A saved state of a virtual device, stored in NAME.avd\snapshots\&lt;name&gt;\.</summary>
public sealed record SnapshotInfo(string Name, string Directory, DateTime SavedAt, long SizeBytes, string? ScreenshotPath)
{
    /// <summary>"default_boot" is the automatic quick-boot state the emulator saves when it closes.</summary>
    public bool IsQuickBoot => Name == SnapshotService.QuickBootName;
    public string DisplayName => IsQuickBoot ? "Quick-boot state (saved automatically on exit)" : Name;
}

/// <summary>
/// Snapshots are the emulator's "save game" feature: the complete state of the virtual machine (RAM, CPU registers,
/// open apps, the screen) written to disk, so you can jump back to that exact moment in seconds.
///
/// While the device runs, everything goes through the emulator console (the same thing the Snapshots page of
/// Extended Controls uses):  adb emu avd snapshot save|load|delete NAME.
/// While it's stopped, a snapshot is just a folder: snapshot.pb (metadata), ram.bin (memory, ~1 GB),
/// textures.bin (GPU state), hardware.ini (the settings it was saved with) and screenshot.png (a thumbnail).
/// </summary>
public sealed partial class SnapshotService
{
    public const string QuickBootName = "default_boot";

    private readonly AppLog _log;
    private readonly AdbService _adb;

    public SnapshotService(AppLog log, AdbService adb)
    {
        _log = log;
        _adb = adb;
    }

    public static IReadOnlyList<SnapshotInfo> List(AvdInfo avd)
    {
        var root = Path.Combine(avd.Directory, "snapshots");
        if (!Directory.Exists(root)) return [];
        var list = new List<SnapshotInfo>();
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var pb = Path.Combine(dir, "snapshot.pb");
            // A failed "load NAME" leaves a folder with only a tiny snapshot.pb (the emulator counts failures there),
            // so a real snapshot must also have its memory image.
            if (!File.Exists(pb)) continue;
            if (!File.Exists(Path.Combine(dir, "ram.bin")) && !File.Exists(Path.Combine(dir, "ram.img"))) continue;
            var name = Path.GetFileName(dir);
            var screenshot = Path.Combine(dir, "screenshot.png");
            // The quick-boot ram.img is a sparse, memory-mapped file: its "size" is the full guest RAM, not what's used.
            var size = name == QuickBootName ? 0 : Directory.EnumerateFiles(dir).Sum(f => new FileInfo(f).Length);
            list.Add(new SnapshotInfo(name, dir, File.GetLastWriteTime(pb), size, File.Exists(screenshot) ? screenshot : null));
        }
        // Your own snapshots newest first, the automatic quick-boot state last.
        return list.OrderBy(s => s.IsQuickBoot).ThenByDescending(s => s.SavedAt).ToList();
    }

    /// <summary>Null if the name is fine, otherwise why not.</summary>
    public static string? ValidateName(string name, IEnumerable<SnapshotInfo> existing)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Enter a name for the snapshot.";
        if (!SafeName().IsMatch(name)) return "Use only letters, digits, '.', '_' and '-' (no spaces), at most 64 characters.";
        if (name == QuickBootName) return "\"default_boot\" is reserved for the automatic quick-boot state.";
        if (existing.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return $"A snapshot named \"{name}\" already exists.";
        return null;
    }

    public static string SuggestName() => $"snap_{DateTime.Now:yyyyMMdd_HHmm}";

    public async Task SaveAsync(string serial, string name, CancellationToken ct)
    {
        _log.Info($"Saving snapshot \"{name}\" on {serial}…");
        var error = await _adb.EmuCommandAsync(serial, ["avd", "snapshot", "save", name], ct);
        if (error is not null) throw Friendly("save", name, error);
        _log.Info($"Saved snapshot \"{name}\".");
    }

    public async Task LoadAsync(string serial, string name, CancellationToken ct)
    {
        _log.Info($"Loading snapshot \"{name}\" on {serial}…");
        var error = await _adb.EmuCommandAsync(serial, ["avd", "snapshot", "load", name], ct);
        if (error is not null) throw Friendly("load", name, error);
        _log.Info($"Loaded snapshot \"{name}\".");
    }

    /// <param name="serial">The running device's serial, or null if it's stopped (then the folder is deleted).</param>
    public async Task DeleteAsync(SnapshotInfo snapshot, string? serial, CancellationToken ct)
    {
        if (serial is not null)
        {
            if (snapshot.IsQuickBoot)
                throw new DroidLauncherException("The quick-boot state is in use while the device runs. Stop the device first, then delete it.");
            var error = await _adb.EmuCommandAsync(serial, ["avd", "snapshot", "delete", snapshot.Name], ct);
            if (error is not null) throw Friendly("delete", snapshot.Name, error);
        }
        else
        {
            await Task.Run(() => Directory.Delete(snapshot.Directory, recursive: true), ct);
        }
        _log.Info($"Deleted snapshot \"{snapshot.Name}\".");
    }

    internal static DroidLauncherException Friendly(string action, string name, string consoleError)
    {
        var e = consoleError.ToLowerInvariant();
        var message = action switch
        {
            "load" when e.Contains("does not have the requested snapshot") || e.Contains("doesn't exist") =>
                $"The snapshot \"{name}\" doesn't exist (anymore). Refresh the list.",
            "load" => $"The emulator couldn't load the snapshot \"{name}\". Snapshots only load with the same device settings, " +
                      "system image and emulator version they were saved with; if any of these changed, it can't be used anymore.",
            "save" when e.Contains("space") => $"Not enough disk space to save the snapshot \"{name}\" (it needs roughly as much as the device's RAM).",
            _ => $"The emulator couldn't {action} the snapshot \"{name}\".",
        };
        return new DroidLauncherException($"{message}\n\nThe emulator said: {consoleError}", $"snapshot {action} {name}: {consoleError}");
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex SafeName();
}
