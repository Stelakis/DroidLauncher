using DroidLauncher.Core.Logging;

namespace DroidLauncher.Core.Sdk;

/// <summary>
/// Moves SDK components from a bad location (like a drive root) into a proper SDK folder.
/// Only known SDK folder names are touched. Everything else in the old location stays where it is.
/// </summary>
public static class SdkRelocator
{
    public static readonly string[] ComponentFolders =
        ["cmdline-tools", "platform-tools", "emulator", "licenses", "system-images", "platforms", "build-tools", "skins"];

    /// <summary>Component folders that exist in <paramref name="from"/> and not yet in <paramref name="to"/>.</summary>
    public static IReadOnlyList<string> FindMovable(string from, string to) =>
        ComponentFolders.Where(c => Directory.Exists(Path.Combine(from, c)) && !Directory.Exists(Path.Combine(to, c))).ToList();

    public static void Move(string from, string to, IEnumerable<string> components, AppLog log)
    {
        Directory.CreateDirectory(to);
        foreach (var c in components)
        {
            var src = Path.Combine(from, c);
            var dst = Path.Combine(to, c);
            log.Info($"Moving {src} → {dst}");
            // Same drive: an instant rename. Different drive: Directory.Move throws, and the user sees the error.
            Directory.Move(src, dst);
        }
    }
}
