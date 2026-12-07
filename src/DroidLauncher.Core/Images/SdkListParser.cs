using System.Text.RegularExpressions;

namespace DroidLauncher.Core.Images;

/// <summary>One row of a package listing. Path always uses the classic ';' form.</summary>
public sealed record SdkPackageRow(string Path, string Version, string? UpdateVersion, string Description);

public sealed record SdkListing(IReadOnlyList<SdkPackageRow> Installed, IReadOnlyList<SdkPackageRow> Available);

/// <summary>
/// Parses the package list printed by either tool:
///
/// Android CLI ("android sdk list --all"), columns separated by runs of spaces:
///   Installed packages:
///     cmdline-tools/latest     unknown   ->   24.0.0  Android SDK Command-line Tools (latest)
///   Available packages:
///     system-images/android-36/google_apis/x86_64     7.0.0     Google APIs Intel x86_64 Atom System Image
///
/// Classic sdkmanager ("sdkmanager --list"), columns separated by '|':
///   Available Packages:
///     Path                                         | Version | Description
///     -------                                      | ------- | -------
///     system-images;android-34;google_apis;x86_64  | 14      | Google APIs Intel x86_64 Atom System Image
/// </summary>
public static partial class SdkListParser
{
    public static SdkListing Parse(string output)
    {
        var installed = new List<SdkPackageRow>();
        var available = new List<SdkPackageRow>();
        List<SdkPackageRow>? current = null;

        foreach (var raw in output.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;

            if (trimmed.StartsWith("Installed packages", StringComparison.OrdinalIgnoreCase)) { current = installed; continue; }
            if (trimmed.StartsWith("Available packages", StringComparison.OrdinalIgnoreCase)) { current = available; continue; }
            if (trimmed.StartsWith("Available updates", StringComparison.OrdinalIgnoreCase)) { current = null; continue; }
            if (current is null || !char.IsWhiteSpace(line[0])) continue; // package rows are indented
            if (trimmed.StartsWith('(')) continue;                       // "(no installed packages match …)"

            var row = ParseRow(trimmed);
            if (row is not null) current.Add(row);
        }
        return new SdkListing(installed, available);
    }

    internal static SdkPackageRow? ParseRow(string line)
    {
        string[] cols = line.Contains('|')
            ? line.Split('|', StringSplitOptions.TrimEntries)
            : ColumnGap().Split(line);
        if (cols.Length < 2) return null;

        var path = cols[0].Trim();
        if (path is "Path" || path.StartsWith("---", StringComparison.Ordinal)) return null; // classic table header
        path = path.Replace('/', ';');

        string version = cols[1].Trim();
        string? update = null;
        int descIndex = 2;
        if (cols.Length > 3 && cols[2].Trim() == "->") // "unknown  ->  24.0.0"
        {
            update = cols[3].Trim();
            descIndex = 4;
        }
        var description = cols.Length > descIndex ? cols[descIndex].Trim() : "";
        return new SdkPackageRow(path, version, update, description);
    }

    /// <summary>Turns package rows into x86_64 system images.</summary>
    public static IEnumerable<SystemImage> X86_64Images(IEnumerable<SdkPackageRow> rows)
    {
        foreach (var r in rows)
        {
            var parts = r.Path.Split(';');
            if (parts.Length == 4 && parts[0] == "system-images" && parts[3] == "x86_64")
                yield return new SystemImage(parts[1], parts[2], parts[3], r.Version, r.Description);
        }
    }

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex ColumnGap();
}
