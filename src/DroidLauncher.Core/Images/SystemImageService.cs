using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Processes;
using DroidLauncher.Core.Sdk;

namespace DroidLauncher.Core.Images;

/// <summary>
/// Lists, installs and removes x86_64 system images.
///  • Available images: asked from the tool (network, a few seconds).
///  • Installed images: read straight from &lt;sdk&gt;\system-images\…\source.properties (instant, works offline).
/// </summary>
public sealed class SystemImageService
{
    private readonly ProcessRunner _runner;
    private readonly SdkEnvironment _env;
    private readonly SdkManagerService _sdkManager;
    private readonly AppLog _log;

    public SystemImageService(ProcessRunner runner, SdkEnvironment env, SdkManagerService sdkManager, AppLog log)
    {
        _runner = runner;
        _env = env;
        _sdkManager = sdkManager;
        _log = log;
    }

    public async Task<IReadOnlyList<SystemImage>> ListAvailableAsync(CancellationToken ct)
    {
        string exe;
        List<string> args;
        ProcessOptions options;
        if (_env.UsesAndroidCli)
        {
            exe = _env.AndroidCliPath;
            args = [.. _env.AndroidCliBaseArgs, "sdk", "list", "--all"];
            options = _env.CreateOptions("android");
        }
        else
        {
            exe = _env.SdkManagerPath;
            args = [$"--sdk_root={_env.SdkRootOrDefault}", "--list"];
            options = _env.CreateOptions("sdkmanager");
        }
        options.LogOutput = false; // ~700 lines: we log a summary instead

        var result = await _runner.RunAsync(exe, args, options, ct);
        if (!result.Success)
        {
            _log.Error("Package list failed:" + Environment.NewLine + result.AllOutput);
            throw new DroidLauncherException("Couldn't get the list of system images from Google. Check your internet connection.",
                $"{Path.GetFileName(exe)} exit code {result.ExitCode}");
        }

        var listing = SdkListParser.Parse(result.StdOut);
        var images = SdkListParser.X86_64Images(listing.Available)
            .Concat(SdkListParser.X86_64Images(listing.Installed))
            .DistinctBy(i => i.PackageId)
            .ToList();
        _log.Info($"Package list: {listing.Available.Count} available packages, {images.Count} x86_64 system images.");
        return images;
    }

    /// <summary>Images on disk, found by their source.properties files.</summary>
    public IReadOnlyList<SystemImage> ScanInstalled()
    {
        var root = _env.Sdk?.Root;
        var baseDir = root is null ? null : Path.Combine(root, "system-images");
        if (baseDir is null || !Directory.Exists(baseDir)) return [];

        var list = new List<SystemImage>();
        foreach (var abiDir in Directory.EnumerateDirectories(baseDir, "x86_64", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2 }))
        {
            var tagDir = Path.GetDirectoryName(abiDir)!;
            var platformDir = Path.GetDirectoryName(tagDir)!;
            var props = ReadProperties(Path.Combine(abiDir, "source.properties"));
            list.Add(new SystemImage(Path.GetFileName(platformDir), Path.GetFileName(tagDir), "x86_64",
                props.GetValueOrDefault("Pkg.Revision", "?"), props.GetValueOrDefault("Pkg.Desc", "")));
        }
        return list;
    }

    public Task InstallAsync(SystemImage image, IProgress<OperationProgress> progress, CancellationToken ct) =>
        _sdkManager.InstallAsync([image.PackageId], progress, ct);

    public Task UninstallAsync(SystemImage image, IProgress<OperationProgress> progress, CancellationToken ct) =>
        _sdkManager.UninstallAsync([image.PackageId], progress, ct);

    /// <summary>Reads Java-style "key=value" files (source.properties, config.ini, …).</summary>
    internal static Dictionary<string, string> ReadProperties(string path)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return d;
        foreach (var line in File.ReadLines(path))
        {
            var i = line.IndexOf('=');
            if (i > 0 && !line.TrimStart().StartsWith('#')) d[line[..i].Trim()] = line[(i + 1)..].Trim();
        }
        return d;
    }
}
