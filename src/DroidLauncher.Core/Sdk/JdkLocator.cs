using System.Text.RegularExpressions;

namespace DroidLauncher.Core.Sdk;

public sealed record JdkInfo(string Home, int MajorVersion, string VersionText, string Origin)
{
    public string JavaExe => Path.Combine(Home, "bin", "java.exe");
}

/// <summary>
/// sdkmanager and avdmanager are Java programs; current versions need Java 17 or newer.
/// This finds a suitable JDK without running anything: every JDK has a text file called
/// "release" in its home folder with a line like JAVA_VERSION="21.0.5".
/// </summary>
public static partial class JdkLocator
{
    public const int MinimumMajorVersion = 17;

    /// <summary>The first JDK with version ≥ 17, or null.</summary>
    public static JdkInfo? Locate(string? settingsPath) =>
        FindAll(settingsPath).FirstOrDefault(j => j.MajorVersion >= MinimumMajorVersion);

    /// <summary>Every JDK we can find (including too-old ones, so the UI can say "found Java 8, need 17").</summary>
    public static IEnumerable<JdkInfo> FindAll(string? settingsPath)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (home, origin) in Candidates(settingsPath))
        {
            string full;
            try { full = Path.GetFullPath(home); } catch { continue; }
            if (!seen.Add(full.TrimEnd('\\'))) continue;
            var info = Inspect(full, origin);
            if (info is not null) yield return info;
        }
    }

    public static JdkInfo? Inspect(string home, string origin)
    {
        if (!File.Exists(Path.Combine(home, "bin", "java.exe"))) return null;
        var releaseFile = Path.Combine(home, "release");
        if (!File.Exists(releaseFile)) return null;
        var (major, text) = ParseReleaseFile(File.ReadAllText(releaseFile));
        return major is null ? null : new JdkInfo(home, major.Value, text!, origin);
    }

    /// <summary>Extracts the version from a JDK "release" file.</summary>
    internal static (int? Major, string? Text) ParseReleaseFile(string content)
    {
        var m = JavaVersionLine().Match(content);
        if (!m.Success) return (null, null);
        var text = m.Groups[1].Value;
        return (ParseMajor(text), text);
    }

    /// <summary>"1.8.0_392" → 8 (old scheme), "17.0.9" → 17, "21" → 21.</summary>
    internal static int? ParseMajor(string version)
    {
        var parts = version.Split('.', '_', '-', '+');
        if (!int.TryParse(parts[0], out var first)) return null;
        if (first == 1 && parts.Length > 1 && int.TryParse(parts[1], out var second)) return second;
        return first;
    }

    private static IEnumerable<(string Home, string Origin)> Candidates(string? settingsPath)
    {
        if (!string.IsNullOrWhiteSpace(settingsPath)) yield return (settingsPath, "settings");

        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(javaHome)) yield return (javaHome, "JAVA_HOME");

        // Common install folders of the main JDK vendors, newest first.
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach (var vendorDir in new[] { "Microsoft", "Eclipse Adoptium", "Java", "Zulu", "Amazon Corretto", "BellSoft" })
        {
            var dir = Path.Combine(programFiles, vendorDir);
            if (!Directory.Exists(dir)) continue;
            foreach (var jdk in Directory.GetDirectories(dir).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                yield return (jdk, vendorDir);
        }

        // Android Studio ships its own JDK ("JetBrains Runtime").
        yield return (Path.Combine(programFiles, "Android", "Android Studio", "jbr"), "Android Studio");

        // java.exe somewhere on PATH → its parent folder is the JDK home.
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string? home = null;
            try
            {
                if (File.Exists(Path.Combine(dir, "java.exe"))) home = Path.GetDirectoryName(dir.TrimEnd('\\'));
            }
            catch (ArgumentException) { /* malformed PATH entry */ }
            if (home is not null) yield return (home, "PATH");
        }
    }

    [GeneratedRegex("""^JAVA_VERSION="([^"]+)"\r?$""", RegexOptions.Multiline)]
    private static partial Regex JavaVersionLine();
}
