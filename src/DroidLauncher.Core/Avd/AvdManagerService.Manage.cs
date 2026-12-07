using System.Text;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Images;
using DroidLauncher.Core.Sdk;

namespace DroidLauncher.Core.Avd;

/// <summary>Rename, duplicate and wipe. avdmanager has no "copy", and its "move" breaks snapshots (see below).</summary>
public sealed partial class AvdManagerService
{
    public static string? ValidateDisplayName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Please enter a name.";
        if (name.Trim().Length > 60) return "Use at most 60 characters.";
        if (name.Contains('\n') || name.Contains('\r') || name.Contains('=')) return "The name can't contain line breaks or '='.";
        return null;
    }

    /// <summary>
    /// Changes the name shown everywhere (avd.ini.displayname in config.ini), like Android Studio's rename.
    /// The AVD's ID (its folder and NAME.ini) stays the same on purpose: "avdmanager move -r" can rename those too,
    /// but snapshots store the folder's full path, so after a real rename none of them would load anymore.
    /// </summary>
    public void Rename(AvdInfo avd, string displayName)
    {
        if (ValidateDisplayName(displayName) is { } problem) throw new DroidLauncherException(problem);
        var config = AvdConfigFile.Load(avd.ConfigPath);
        config.Set("avd.ini.displayname", displayName.Trim());
        config.Save();
        _log.Info($"Renamed {avd.Name}: \"{avd.Title}\" → \"{displayName.Trim()}\"");
    }

    /// <summary>
    /// Files and folders not copied by Duplicate:
    ///  snapshots\              saved states contain the original folder's path, so the copy couldn't load them
    ///  *.lock                  "in use" markers of a running emulator
    ///  hardware-qemu.ini, emu-launch-params.txt, read-snapshot.txt, snapshot.trace, tmpAdbCmds\
    ///                          written by the emulator at each launch (with the old paths)
    ///  config.ini.bak-*        DroidLauncher's backups of the original's settings
    /// The disk images are copied: their .qcow2 overlays name their base file relatively ("userdata-qemu.img"),
    /// so the copy uses its own files.
    /// </summary>
    internal static bool SkipWhenCopying(string relativePath)
    {
        var p = relativePath.Replace('/', '\\');
        var first = p.Split('\\')[0];
        if (first.Equals("snapshots", StringComparison.OrdinalIgnoreCase) || first.Equals("tmpAdbCmds", StringComparison.OrdinalIgnoreCase))
            return true;
        if (p.Contains('\\')) return false; // other sub-folders (data, modem_simulator) are copied as they are
        return p.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("config.ini.bak-", StringComparison.OrdinalIgnoreCase)
            || p.Equals("config.ini.tmp", StringComparison.OrdinalIgnoreCase)
            || p is "hardware-qemu.ini" or "emu-launch-params.txt" or "read-snapshot.txt" or "snapshot.trace";
    }

    /// <summary>
    /// Copies the AVD to a new one: NEWNAME.avd\ (everything except what <see cref="SkipWhenCopying"/> lists)
    /// plus the pointer file NEWNAME.ini. The copy has the same apps and data and starts with a cold boot.
    /// </summary>
    public async Task<AvdInfo> DuplicateAsync(AvdInfo avd, string newName, IProgress<OperationProgress> progress, CancellationToken ct)
    {
        ThrowIfRunning(avd, "duplicate");
        if (ValidateName(newName) is { } problem) throw new DroidLauncherException(problem);

        var home = AvdRepository.AvdHome;
        var targetDir = Path.Combine(home, newName + ".avd");
        if (Directory.Exists(targetDir)) throw new DroidLauncherException($"The folder {targetDir} already exists. Choose another name.");

        var files = Directory.EnumerateFiles(avd.Directory, "*", SearchOption.AllDirectories)
            .Select(f => (Full: f, Rel: Path.GetRelativePath(avd.Directory, f)))
            .Where(f => !SkipWhenCopying(f.Rel))
            .ToList();
        var total = Math.Max(1, files.Sum(f => new FileInfo(f.Full).Length));
        long done = 0;

        _log.Info($"Duplicating {avd.Name} → {newName} ({total / 1048576} MB)…");
        try
        {
            var buffer = new byte[4 * 1024 * 1024];
            foreach (var (full, rel) in files)
            {
                var dest = Path.Combine(targetDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                await using var src = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, useAsync: true);
                await using var dst = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, useAsync: true);
                int n;
                while ((n = await src.ReadAsync(buffer, ct)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                    done += n;
                    progress.Report(new((double)done / total,$"Copying {rel}… {done / 1048576} of {total / 1048576} MB"));
                }
            }

            // The emulator finds AVDs through NAME.ini next to the folder.
            var oldPointer = SystemImageService.ReadProperties(Path.Combine(home, avd.Name + ".ini"));
            File.WriteAllText(Path.Combine(home, newName + ".ini"), PointerFile(home, newName, oldPointer.GetValueOrDefault("target")), new UTF8Encoding(false));

            var config = AvdConfigFile.Load(Path.Combine(targetDir, "config.ini"));
            config.Set("avd.ini.displayname", newName.Replace('_', ' '));
            if (config.Get("AvdId") is not null) config.Set("AvdId", newName);
            config.Save();
        }
        catch
        {
            // Never leave half a copy behind.
            try { Directory.Delete(targetDir, true); } catch { /* best effort */ }
            try { File.Delete(Path.Combine(home, newName + ".ini")); } catch { /* best effort */ }
            throw;
        }

        _log.Info($"Duplicated {avd.Name} → {newName}");
        return _repo.List().First(a => a.Name.Equals(newName, StringComparison.OrdinalIgnoreCase));
    }

    internal static string PointerFile(string avdHome, string name, string? target)
    {
        var sb = new StringBuilder();
        sb.Append("avd.ini.encoding=UTF-8\r\n");
        sb.Append($"path={Path.Combine(avdHome, name + ".avd")}\r\n");
        sb.Append($"path.rel=avd\\{name}.avd\r\n");
        if (!string.IsNullOrEmpty(target)) sb.Append($"target={target}\r\n");
        return sb.ToString();
    }

    /// <summary>
    /// First half of "Wipe data": deletes the snapshots (they belong to the old data and couldn't be used after the
    /// wipe). The second half is launching with -wipe-data, which makes the emulator reset the user data partition
    /// to the system image's factory state. Returns how many snapshots were removed.
    /// </summary>
    public int PrepareWipe(AvdInfo avd)
    {
        ThrowIfRunning(avd, "wipe");
        var dir = Path.Combine(avd.Directory, "snapshots");
        if (!Directory.Exists(dir)) return 0;
        var count = Directory.GetDirectories(dir).Length;
        Directory.Delete(dir, true);
        _log.Info($"Wipe {avd.Name}: deleted {count} snapshot(s)");
        return count;
    }
}
