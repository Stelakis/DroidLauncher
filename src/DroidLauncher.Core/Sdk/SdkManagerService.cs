using System.Text.RegularExpressions;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Processes;

namespace DroidLauncher.Core.Sdk;

/// <summary>Wraps sdkmanager.bat: installing/uninstalling SDK packages.</summary>
public sealed partial class SdkManagerService
{
    private readonly ProcessRunner _runner;
    private readonly SdkEnvironment _env;

    public SdkManagerService(ProcessRunner runner, SdkEnvironment env)
    {
        _runner = runner;
        _env = env;
    }

    /// <summary>
    /// Installs packages, e.g. "platform-tools", "emulator", "system-images;android-34;google_apis;x86_64".
    /// Licenses must already be accepted (see <see cref="LicenseService"/>). If one isn't,
    /// sdkmanager would ask on stdin. We send "n", so it skips the package instead of hanging.
    /// </summary>
    public async Task InstallAsync(IReadOnlyList<string> packages, IProgress<OperationProgress> progress, CancellationToken ct)
    {
        var options = _env.CreateOptions("sdkmanager");
        options.StandardInput = "n\n";
        options.OnLine = line =>
        {
            if (TryParseProgress(line, out var pct, out var text))
                progress.Report(new(pct / 100.0, text.Length > 0 ? text : $"Installing… {pct}%"));
        };

        var args = new List<string> { $"--sdk_root={_env.SdkRootOrDefault}", "--install" };
        args.AddRange(packages);

        var result = await _runner.RunAsync(_env.SdkManagerPath, args, options, ct);
        var output = result.AllOutput;

        if (output.Contains("license is not accepted", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("licences not accepted", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("Accept? (y/N)", StringComparison.Ordinal))
        {
            throw new DroidLauncherException("Some SDK licenses haven't been accepted yet. Review and accept them on the Setup page, then try again.",
                "sdkmanager skipped packages: license not accepted");
        }
        if (!result.Success)
        {
            throw new DroidLauncherException($"sdkmanager couldn't install {string.Join(", ", packages)}. See the log for its output.",
                $"sdkmanager exit code {result.ExitCode}");
        }
        _env.Refresh();
    }

    public async Task UninstallAsync(IReadOnlyList<string> packages, IProgress<OperationProgress> progress, CancellationToken ct)
    {
        progress.Report(new(null, "Uninstalling…"));
        var args = new List<string> { $"--sdk_root={_env.SdkRootOrDefault}", "--uninstall" };
        args.AddRange(packages);
        var result = await _runner.RunAsync(_env.SdkManagerPath, args, _env.CreateOptions("sdkmanager"), ct);
        if (!result.Success)
            throw new DroidLauncherException($"sdkmanager couldn't uninstall {string.Join(", ", packages)}.",
                $"sdkmanager exit code {result.ExitCode}");
        _env.Refresh();
    }

    /// <summary>Parses sdkmanager's progress line: "[=======       ] 20% Downloading emulator-windows.zip..."</summary>
    internal static bool TryParseProgress(string line, out int percent, out string text)
    {
        var m = ProgressLine().Match(line);
        if (m.Success && int.TryParse(m.Groups[1].Value, out percent))
        {
            text = m.Groups[2].Value.Trim();
            return true;
        }
        percent = 0;
        text = "";
        return false;
    }

    [GeneratedRegex(@"^\s*\[[=\s]*\]\s*(\d{1,3})%\s*(.*)$")]
    private static partial Regex ProgressLine();
}
