using System.Text.RegularExpressions;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Images;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Processes;
using DroidLauncher.Core.Sdk;

namespace DroidLauncher.Core.Avd;

/// <summary>Wraps avdmanager.bat (device profiles, create, delete) and mksdcard.exe (SD card images).</summary>
public sealed partial class AvdManagerService
{
    private readonly ProcessRunner _runner;
    private readonly SdkEnvironment _env;
    private readonly AvdRepository _repo;
    private readonly AppLog _log;
    private IReadOnlyList<DeviceProfile>? _deviceCache;

    public AvdManagerService(ProcessRunner runner, SdkEnvironment env, AvdRepository repo, AppLog log)
    {
        _runner = runner;
        _env = env;
        _repo = repo;
        _log = log;
    }

    public async Task<IReadOnlyList<DeviceProfile>> ListDevicesAsync(CancellationToken ct)
    {
        if (_deviceCache is not null) return _deviceCache; // the list only changes with a cmdline-tools update
        var options = _env.CreateOptions("avdmanager");
        options.LogOutput = false;
        var r = await _runner.RunAsync(_env.AvdManagerPath, ["list", "device"], options, ct);
        if (!r.Success)
        {
            _log.Error("avdmanager list device failed:" + Environment.NewLine + r.AllOutput);
            throw new DroidLauncherException("Couldn't read the list of device models from avdmanager. See the log for details.");
        }
        _deviceCache = DeviceListParser.Parse(r.StdOut);
        _log.Info($"avdmanager: {_deviceCache.Count} device profiles.");
        return _deviceCache;
    }

    /// <summary>Checks an AVD name: letters, digits, '.', '_' and '-' only (avdmanager's own rule), and not taken.</summary>
    public string? ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Please enter a name.";
        if (!NamePattern().IsMatch(name)) return "Use only English letters, digits, '.', '_' and '-' (no spaces).";
        if (_repo.List().Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return $"An AVD named \"{name}\" already exists.";
        return null;
    }

    /// <summary>
    /// Creates an AVD with avdmanager, then writes your settings into its config.ini.
    ///   avdmanager create avd -n NAME -k "system-images;android-36;google_apis;x86_64" -d pixel_7 [--sdcard 512M]
    /// avdmanager asks "Do you wish to create a custom hardware profile? [no]". We answer "no" via stdin,
    /// because the hardware comes from the chosen device profile plus our settings.
    /// </summary>
    public async Task<AvdInfo> CreateAsync(string name, SystemImage image, DeviceProfile device, AvdSettings settings,
        IProgress<OperationProgress> progress, CancellationToken ct)
    {
        if (ValidateName(name) is { } problem) throw new DroidLauncherException(problem);

        progress.Report(new(null, $"Creating {name} with avdmanager…"));
        var args = new List<string> { "create", "avd", "-n", name, "-k", image.PackageId, "-d", device.Id };
        if (settings.SdCardMb > 0) args.AddRange(["--sdcard", $"{settings.SdCardMb}M"]);

        var options = _env.CreateOptions("avdmanager");
        options.StandardInput = "no\n";
        var r = await _runner.RunAsync(_env.AvdManagerPath, args, options, ct);
        if (!r.Success)
            throw new DroidLauncherException(
                r.AllOutput.Contains("Package path is not valid", StringComparison.OrdinalIgnoreCase)
                    ? "That system image isn't installed. Install it on the System images page first."
                    : "avdmanager couldn't create the virtual device. See the log for its output.",
                $"avdmanager exit code {r.ExitCode}");

        var avd = _repo.List().FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new DroidLauncherException("avdmanager reported success, but the new AVD wasn't found.", $"AVD {name} missing in {AvdRepository.AvdHome}");

        progress.Report(new(null, "Applying settings…"));
        var config = AvdConfigFile.Load(avd.ConfigPath);
        // Screen size, density and frame come from the device profile avdmanager just applied;
        // from the form we take only the hardware choices.
        var fromProfile = AvdSettings.ReadFrom(config);
        var final = fromProfile with
        {
            RamMb = settings.RamMb,
            VmHeapMb = settings.VmHeapMb,
            InternalStorageMb = settings.InternalStorageMb,
            SdCardMb = settings.SdCardMb,
            CpuCores = settings.CpuCores,
            Gpu = settings.Gpu,
            Landscape = settings.Landscape,
            HardwareKeyboard = settings.HardwareKeyboard, // profile says "no" for phones; we want the PC keyboard
        };
        final.WriteTo(config, _env.Sdk?.Root);
        config.Set("avd.ini.displayname", name.Replace('_', ' '));
        config.Set("PlayStore.enabled", image.HasPlayStore ? "true" : "false");
        config.Save();
        _log.Info($"Created AVD {name}: {image.Api.FriendlyName}, {image.VariantName}, {device.Name}");
        return avd;
    }

    public async Task DeleteAsync(AvdInfo avd, CancellationToken ct)
    {
        ThrowIfRunning(avd, "delete");
        var r = await _runner.RunAsync(_env.AvdManagerPath, ["delete", "avd", "-n", avd.Name], _env.CreateOptions("avdmanager"), ct);
        if (!r.Success)
            throw new DroidLauncherException($"avdmanager couldn't delete {avd.Name}. See the log for details.", $"exit code {r.ExitCode}");
    }

    /// <summary>Validates and saves settings into config.ini (with a backup). Recreates the SD card if its size changed.</summary>
    public async Task<string?> SaveSettingsAsync(AvdInfo avd, AvdSettings settings, CancellationToken ct)
    {
        ThrowIfRunning(avd, "change the settings of");
        var problems = settings.Validate(SystemInfo.TotalRamMb, SystemInfo.LogicalCores);
        if (problems.Count > 0) throw new DroidLauncherException(string.Join("\n", problems));

        var config = AvdConfigFile.Load(avd.ConfigPath);
        var before = AvdSettings.ReadFrom(config);
        settings.WriteTo(config, _env.Sdk?.Root);
        var backup = config.Save();
        _log.Info($"Saved settings of {avd.Name}" + (backup is null ? "" : $" (backup: {Path.GetFileName(backup)})"));

        if (before.SdCardMb != settings.SdCardMb)
            await RecreateSdCardAsync(avd, settings.SdCardMb, ct);
        return backup;
    }

    /// <summary>
    /// The SD card is a disk image file (sdcard.img) in the AVD folder. Changing its size means a new,
    /// empty image, made with mksdcard.exe (from the emulator package). Files on the old card are lost.
    /// </summary>
    private async Task RecreateSdCardAsync(AvdInfo avd, int sizeMb, CancellationToken ct)
    {
        var img = Path.Combine(avd.Directory, "sdcard.img");
        if (File.Exists(img)) File.Delete(img);
        if (sizeMb <= 0) return;

        var mksdcard = Path.Combine(Path.GetDirectoryName(_env.EmulatorPath)!, "mksdcard.exe");
        var r = await _runner.RunAsync(mksdcard, ["-l", "sdcard", $"{sizeMb}M", img], _env.CreateOptions("mksdcard"), ct);
        if (!r.Success) throw new DroidLauncherException("Couldn't create the new SD card image.", $"mksdcard exit code {r.ExitCode}");
        // No config change needed: the emulator uses sdcard.img in the AVD folder by default.
    }

    private void ThrowIfRunning(AvdInfo avd, string action)
    {
        if (_repo.RunningAvdNames().Contains(avd.Name))
            throw new DroidLauncherException($"{avd.Name} is running. Stop it first, then {action} it.");
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]+$")]
    private static partial Regex NamePattern();
}
