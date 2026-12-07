namespace DroidLauncher.Core.Sdk;

/// <summary>What we found inside an Android SDK folder.</summary>
public sealed class SdkInfo
{
    public required string Root { get; init; }
    /// <summary>Where the path came from: "settings", "ANDROID_SDK_ROOT", "ANDROID_HOME" or "default location".</summary>
    public required string Origin { get; init; }
    public string? SdkManager { get; init; }   // cmdline-tools\latest\bin\sdkmanager.bat
    public string? AvdManager { get; init; }   // cmdline-tools\latest\bin\avdmanager.bat
    /// <summary>
    /// cmdline-tools\latest\bin\android.exe: the new "Android CLI" (Command-line Tools 24+).
    /// From that version on, sdkmanager.bat is only a deprecated wrapper around "android sdk".
    /// </summary>
    public string? AndroidCli { get; init; }
    public string? Emulator { get; init; }     // emulator\emulator.exe
    public string? Adb { get; init; }          // platform-tools\adb.exe

    public bool HasCmdlineTools => SdkManager is not null && AvdManager is not null;
    public bool HasPlatformTools => Adb is not null;
    public bool HasEmulator => Emulator is not null;
    public bool IsComplete => HasCmdlineTools && HasPlatformTools && HasEmulator;
}

/// <summary>
/// Finds the Android SDK. Search order (first existing folder wins):
///   1. the path saved in DroidLauncher settings
///   2. %ANDROID_SDK_ROOT%   (the current official variable)
///   3. %ANDROID_HOME%       (older name, still widely used)
///   4. %LOCALAPPDATA%\Android\Sdk  (where Android Studio installs it)
/// </summary>
public static class SdkLocator
{
    public static string DefaultInstallPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk");

    public static IEnumerable<(string Path, string Origin)> Candidates(string? settingsPath)
    {
        if (!string.IsNullOrWhiteSpace(settingsPath)) yield return (settingsPath, "settings");
        var root = Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT");
        if (!string.IsNullOrWhiteSpace(root)) yield return (root, "ANDROID_SDK_ROOT");
        var home = Environment.GetEnvironmentVariable("ANDROID_HOME");
        if (!string.IsNullOrWhiteSpace(home)) yield return (home, "ANDROID_HOME");
        yield return (DefaultInstallPath, "default location");
    }

    /// <summary>Returns the first existing SDK folder, or null if there is none.</summary>
    public static SdkInfo? Locate(string? settingsPath)
    {
        foreach (var (path, origin) in Candidates(settingsPath))
        {
            if (Directory.Exists(path)) return Inspect(path, origin);
        }
        return null;
    }

    public static SdkInfo Inspect(string root, string origin)
    {
        string? FileIfExists(params string[] parts)
        {
            var p = Path.Combine([root, .. parts]);
            return File.Exists(p) ? p : null;
        }

        var cmdlineBin = FindCmdlineToolsBin(root);
        return new SdkInfo
        {
            Root = root,
            Origin = origin,
            SdkManager = cmdlineBin is null ? null : ExistingOrNull(Path.Combine(cmdlineBin, "sdkmanager.bat")),
            AvdManager = cmdlineBin is null ? null : ExistingOrNull(Path.Combine(cmdlineBin, "avdmanager.bat")),
            AndroidCli = cmdlineBin is null ? null : ExistingOrNull(Path.Combine(cmdlineBin, "android.exe")),
            Emulator = FileIfExists("emulator", "emulator.exe"),
            Adb = FileIfExists("platform-tools", "adb.exe"),
        };
    }

    /// <summary>
    /// cmdline-tools are normally in cmdline-tools\latest. If someone installed a fixed version
    /// (cmdline-tools\19.0), use the highest one.
    /// </summary>
    private static string? FindCmdlineToolsBin(string root)
    {
        var baseDir = Path.Combine(root, "cmdline-tools");
        if (!Directory.Exists(baseDir)) return null;

        var latest = Path.Combine(baseDir, "latest", "bin");
        if (File.Exists(Path.Combine(latest, "sdkmanager.bat"))) return latest;

        return Directory.GetDirectories(baseDir)
            .Select(d => (Dir: d, Version: Version.TryParse(Path.GetFileName(d), out var v) ? v : new Version(0, 0)))
            .OrderByDescending(x => x.Version)
            .Select(x => Path.Combine(x.Dir, "bin"))
            .FirstOrDefault(bin => File.Exists(Path.Combine(bin, "sdkmanager.bat")));
    }

    private static string? ExistingOrNull(string path) => File.Exists(path) ? path : null;

    /// <summary>
    /// Returns why <paramref name="path"/> can't be used as an SDK folder, or null if it's fine.
    ///  • A drive root (E:\) is refused: the SDK tools scan everything inside the SDK folder,
    ///    including protected system folders such as $RECYCLE.BIN, and crash.
    ///  • Non-ASCII characters are refused: the emulator can't handle them in its paths.
    /// </summary>
    public static string? ValidateSdkPath(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception) { return "That isn't a valid folder path."; }

        if (Path.GetPathRoot(full)?.TrimEnd('\\', '/').Equals(full.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) == true)
            return $"{full} is the root of a drive. The Android SDK needs its own folder (for example {SuggestSdkPath(full)}), " +
                   "because the SDK tools scan everything inside it.";
        if (full.Any(c => c > 127))
            return "The path contains non-English characters, which the Android Emulator can't handle. Choose a path with only English letters and digits.";
        return null;
    }

    /// <summary>"E:\" → "E:\Android\Sdk".</summary>
    public static string SuggestSdkPath(string path) =>
        Path.Combine(Path.GetPathRoot(Path.GetFullPath(path)) ?? "C:\\", "Android", "Sdk");
}
