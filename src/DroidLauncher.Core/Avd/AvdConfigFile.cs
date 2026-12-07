using System.Text;

namespace DroidLauncher.Core.Avd;

/// <summary>
/// Reads and safely edits an AVD's config.ini ("key=value" lines).
///
/// Safety rules:
///  • Every original line is kept: comments, unknown keys and their order. Only values we change are touched.
///  • Before every save, the current file is copied to config.ini.bak-yyyyMMdd-HHmmss (the newest 10 are kept).
///  • The new content goes to a temp file first, which then atomically replaces config.ini,
///    so a crash or power cut can never leave a half-written file.
/// </summary>
public sealed class AvdConfigFile
{
    public const int BackupsToKeep = 10;

    private readonly List<string> _lines;
    public string FilePath { get; }

    private AvdConfigFile(string path, List<string> lines)
    {
        FilePath = path;
        _lines = lines;
    }

    public static AvdConfigFile Load(string path) => new(path, File.Exists(path) ? File.ReadAllLines(path).ToList() : []);

    /// <summary>For tests: parse text without a file.</summary>
    internal static AvdConfigFile FromText(string path, string text) =>
        new(path, text.Replace("\r", "").Split('\n').ToList());

    public string? Get(string key)
    {
        var i = IndexOf(key);
        return i < 0 ? null : _lines[i][(_lines[i].IndexOf('=') + 1)..].Trim();
    }

    public void Set(string key, string value)
    {
        if (key.Contains('=') || key.Contains('\n') || value.Contains('\n'))
            throw new ArgumentException($"Invalid config entry {key}={value}");
        var i = IndexOf(key);
        var line = $"{key}={value}";
        if (i >= 0) _lines[i] = line;
        else
        {
            // Append after the last non-empty line, so the file doesn't grow blank gaps.
            int insertAt = _lines.FindLastIndex(l => l.Trim().Length > 0) + 1;
            _lines.Insert(insertAt, line);
        }
    }

    public bool Remove(string key)
    {
        var i = IndexOf(key);
        if (i < 0) return false;
        _lines.RemoveAt(i);
        return true;
    }

    public IReadOnlyDictionary<string, string> ToDictionary()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in _lines)
        {
            var eq = l.IndexOf('=');
            if (eq > 0 && !l.TrimStart().StartsWith('#')) d[l[..eq].Trim()] = l[(eq + 1)..].Trim();
        }
        return d;
    }

    public string ToText() => string.Join(Environment.NewLine, _lines).TrimEnd() + Environment.NewLine;

    /// <summary>Backs up the existing file, then atomically writes the new content. Returns the backup path (or null).</summary>
    public string? Save()
    {
        string? backup = null;
        if (File.Exists(FilePath))
        {
            backup = $"{FilePath}.bak-{DateTime.Now:yyyyMMdd-HHmmss}";
            if (File.Exists(backup)) backup = $"{FilePath}.bak-{DateTime.Now:yyyyMMdd-HHmmss-fff}";
            File.Copy(FilePath, backup);
            PruneBackups();
        }

        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, ToText(), new UTF8Encoding(false));
        if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
        else File.Move(tmp, FilePath);
        return backup;
    }

    private void PruneBackups()
    {
        var dir = Path.GetDirectoryName(FilePath)!;
        var old = Directory.GetFiles(dir, Path.GetFileName(FilePath) + ".bak-*")
            .OrderByDescending(f => f, StringComparer.Ordinal) // the timestamp format sorts chronologically
            .Skip(BackupsToKeep);
        foreach (var f in old) { try { File.Delete(f); } catch { /* best effort */ } }
    }

    private int IndexOf(string key) => _lines.FindIndex(l =>
    {
        var eq = l.IndexOf('=');
        return eq > 0 && !l.TrimStart().StartsWith('#') && l[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase);
    });
}
