using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using DroidLauncher.Core.Errors;

namespace DroidLauncher.Core.Apps;

/// <summary>A data file to copy to the device after the APKs, e.g. a game's .obb expansion file.</summary>
public sealed record ObbFile(string LocalPath, string RemotePath);

/// <summary>
/// One app to install: one APK, or several APKs that together make up one app (a "split APK"),
/// plus optional .obb data files.
/// </summary>
public sealed record InstallJob(string Title, IReadOnlyList<string> Apks, IReadOnlyList<ObbFile> Obbs, string? PackageName = null)
{
    public bool IsSplit => Apks.Count > 1;
}

/// <summary>How a set of dropped .apk files should be treated.</summary>
public enum ApkGrouping
{
    /// <summary>One .apk, or several clearly separate apps.</summary>
    Separate,
    /// <summary>The file names show they are parts of one app (base.apk, split_config.*.apk, …).</summary>
    SplitSet,
    /// <summary>Several .apk files with ordinary names: we can't tell, so ask.</summary>
    Ambiguous,
}

/// <summary>
/// Turns dropped files into install jobs.
///
/// Three formats:
///  • .apk   the normal Android package: a zip with the app's code (classes.dex), resources and manifest.
///  • split  since Android 5, Google Play can deliver one app as a "base" APK plus "config" splits for one
///           CPU type, screen density and language each. They must be installed together, in one step
///           ("adb install-multiple"). People share them as a folder of .apk files.
///  • .xapk  a zip made by third-party app stores (e.g. APKPure): the APK(s) of one app, a manifest.json,
///           and sometimes .obb expansion files (large game data that lives in /sdcard/Android/obb/&lt;package&gt;/).
/// </summary>
public static partial class InstallPlanner
{
    public static readonly string[] SupportedExtensions = [".apk", ".xapk"];

    /// <summary>CPU types ("ABIs") that can appear in split names, e.g. split_config.arm64_v8a.apk.</summary>
    private static readonly string[] KnownAbis = ["arm64_v8a", "armeabi_v7a", "armeabi", "x86_64", "x86", "mips64", "mips", "riscv64"];

    public static bool IsSupported(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static ApkGrouping Classify(IReadOnlyList<string> apks)
    {
        if (apks.Count <= 1) return ApkGrouping.Separate;
        return apks.Any(a => SplitName().IsMatch(Path.GetFileName(a))) ? ApkGrouping.SplitSet : ApkGrouping.Ambiguous;
    }

    /// <param name="apks">Dropped .apk files.</param>
    /// <param name="asSplitSet">true: one app made of all these files. false: one app per file.</param>
    public static IReadOnlyList<InstallJob> PlanApks(IReadOnlyList<string> apks, bool asSplitSet)
    {
        if (apks.Count == 0) return [];
        if (!asSplitSet || apks.Count == 1)
            return apks.Select(a => new InstallJob(Path.GetFileName(a), [a], [])).ToList();

        var baseApk = apks.FirstOrDefault(a => Path.GetFileNameWithoutExtension(a).StartsWith("base", StringComparison.OrdinalIgnoreCase)) ?? apks[0];
        var title = Path.GetFileName(Path.GetDirectoryName(baseApk)) is { Length: > 0 } folder ? $"{folder} (split APK)" : "Split APK";
        return [new InstallJob(title, apks, [])];
    }

    /// <summary>
    /// Unpacks an .xapk into <paramref name="extractTo"/> and describes what to install.
    /// Throws a friendly <see cref="DroidLauncherException"/> if the file isn't a valid .xapk.
    /// </summary>
    public static InstallJob PlanXapk(string xapkPath, string extractTo, Action<string>? progress = null, CancellationToken ct = default)
    {
        var name = Path.GetFileName(xapkPath);
        try
        {
            Directory.CreateDirectory(extractTo);
            using (var zip = ZipFile.OpenRead(xapkPath))
            {
                var root = Path.GetFullPath(extractTo) + Path.DirectorySeparatorChar;
                var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
                for (int i = 0; i < entries.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var target = Path.GetFullPath(Path.Combine(extractTo, entries[i].FullName));
                    // "Zip slip" protection: an entry like ..\..\Windows\x must not escape the folder.
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    progress?.Invoke($"Unpacking {name} ({i + 1}/{entries.Count})…");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entries[i].ExtractToFile(target, overwrite: true);
                }
            }
        }
        catch (InvalidDataException ex)
        {
            throw new DroidLauncherException($"\"{name}\" is not a valid .xapk file (it isn't a readable zip archive). It may be damaged or incomplete.",
                $"Bad xapk {xapkPath}", ex);
        }

        var manifestPath = Path.Combine(extractTo, "manifest.json");
        return File.Exists(manifestPath)
            ? FromManifest(name, extractTo, File.ReadAllText(manifestPath))
            : FromLayout(name, extractTo);
    }

    /// <summary>manifest.json: package_name, name, split_apks[{file,id}], expansions[{file,install_path}].</summary>
    internal static InstallJob FromManifest(string fileName, string dir, string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var r = doc.RootElement;
        string? Str(JsonElement e, string prop) => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        var package = Str(r, "package_name");
        var title = Str(r, "name") ?? package ?? fileName;

        var apks = new List<string>();
        if (r.TryGetProperty("split_apks", out var splits) && splits.ValueKind == JsonValueKind.Array)
            foreach (var s in splits.EnumerateArray())
                if (Str(s, "file") is { } f) apks.Add(Path.Combine(dir, f));
        if (apks.Count == 0) // older .xapk: one APK, usually named after the package
            apks.AddRange(Directory.GetFiles(dir, "*.apk"));

        var obbs = new List<ObbFile>();
        if (r.TryGetProperty("expansions", out var exp) && exp.ValueKind == JsonValueKind.Array)
            foreach (var e in exp.EnumerateArray())
                if (Str(e, "file") is { } f)
                    obbs.Add(new ObbFile(Path.Combine(dir, f), "/sdcard/" + (Str(e, "install_path") ?? f).Replace('\\', '/').TrimStart('/')));
        if (obbs.Count == 0) obbs.AddRange(ObbsInLayout(dir));

        var missing = apks.Concat(obbs.Select(o => o.LocalPath)).Where(p => !File.Exists(p)).ToList();
        if (apks.Count == 0 || missing.Count > 0)
            throw new DroidLauncherException($"\"{fileName}\" is incomplete: some files listed in its manifest are missing.",
                "Missing in xapk: " + string.Join(", ", missing));
        return new InstallJob(title, apks, obbs, package);
    }

    /// <summary>No manifest.json: APKs in the root, OBBs under Android/obb/&lt;package&gt;/.</summary>
    private static InstallJob FromLayout(string fileName, string dir)
    {
        var apks = Directory.GetFiles(dir, "*.apk");
        if (apks.Length == 0)
            throw new DroidLauncherException($"\"{fileName}\" contains no .apk file, so there's nothing to install.");
        return new InstallJob(Path.GetFileNameWithoutExtension(fileName), apks, ObbsInLayout(dir).ToList());
    }

    private static IEnumerable<ObbFile> ObbsInLayout(string dir)
    {
        var obbRoot = Path.Combine(dir, "Android", "obb");
        if (!Directory.Exists(obbRoot)) yield break;
        foreach (var f in Directory.EnumerateFiles(obbRoot, "*", SearchOption.AllDirectories))
            yield return new ObbFile(f, "/sdcard/" + Path.GetRelativePath(dir, f).Replace('\\', '/'));
    }

    /// <summary>
    /// Keeps only the CPU-specific split that fits the device best. A split app often ships native code for
    /// several CPUs (config.arm64_v8a.apk, config.x86_64.apk, …), but the device needs exactly one.
    /// <paramref name="deviceAbis"/> is ro.product.cpu.abilist, best first, e.g. "x86_64,x86,arm64-v8a"
    /// (an x86_64 emulator with ARM translation lists ARM too, after its own types).
    /// Splits without a CPU type (base, density, language) are always kept. If no CPU split matches,
    /// all are kept and Android reports the problem.
    /// </summary>
    public static IReadOnlyList<string> SelectSplitsForDevice(IReadOnlyList<string> apks, IReadOnlyList<string> deviceAbis)
    {
        var byAbi = apks.Select(a => (Apk: a, Abi: AbiOf(a))).ToList();
        var abiSplits = byAbi.Where(x => x.Abi is not null).ToList();
        if (abiSplits.Count <= 1) return apks;

        foreach (var wanted in deviceAbis.Select(a => a.Trim().Replace('-', '_')))
        {
            var match = abiSplits.FirstOrDefault(x => x.Abi == wanted);
            if (match.Apk is not null)
                return byAbi.Where(x => x.Abi is null || x.Apk == match.Apk).Select(x => x.Apk).ToList();
        }
        return apks;
    }

    /// <summary>
    /// CPU types the app has native code for: an APK is a zip, and native libraries live in lib/&lt;abi&gt;/*.so
    /// (e.g. lib/arm64-v8a/libchrome.so). Empty = pure Java/Kotlin app, which runs on any CPU.
    /// </summary>
    public static IReadOnlyList<string> NativeAbisOf(IEnumerable<string> apks)
    {
        var abis = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var apk in apks)
        {
            try
            {
                using var zip = ZipFile.OpenRead(apk);
                foreach (var e in zip.Entries)
                {
                    var parts = e.FullName.Split('/');
                    if (parts.Length >= 3 && parts[0] == "lib" && parts[^1].EndsWith(".so", StringComparison.OrdinalIgnoreCase))
                        abis.Add(parts[1]);
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException) { /* unreadable: the install itself reports that */ }
        }
        return [.. abis];
    }

    /// <summary>"split_config.arm64_v8a.apk" / "config.x86_64.apk" / "base-x86_64.apk" → the ABI, else null.</summary>
    internal static string? AbiOf(string apkPath)
    {
        var n = Path.GetFileNameWithoutExtension(apkPath).ToLowerInvariant();
        return KnownAbis.FirstOrDefault(abi => n.EndsWith("." + abi) || n.EndsWith("-" + abi));
    }

    // base.apk, base-master.apk, split_config.xxhdpi.apk, config.en.apk, com.foo.apk + config.*.apk
    [GeneratedRegex(@"^(base([-.].*)?|split_.*|config\..*)\.apk$", RegexOptions.IgnoreCase)]
    private static partial Regex SplitName();
}
