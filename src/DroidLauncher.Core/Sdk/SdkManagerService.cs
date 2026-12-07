using System.Text.RegularExpressions;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Processes;

namespace DroidLauncher.Core.Sdk;

/// <summary>
/// Installs/removes SDK packages ("platform-tools", "emulator", "system-images;android-34;google_apis;x86_64").
///
/// Two backends, picked automatically:
///  • Command-line Tools 24+ ship Google's new Android CLI (android.exe). There, sdkmanager.bat is a
///    deprecated wrapper that just calls "android sdk …", and that wrapper breaks on some paths
///    (e.g. a trailing backslash). So we call android.exe directly: "android sdk install …".
///  • Older Command-line Tools: the classic sdkmanager.bat.
/// </summary>
public sealed partial class SdkManagerService
{
    private readonly ProcessRunner _runner;
    private readonly SdkEnvironment _env;

    public SdkManagerService(ProcessRunner runner, SdkEnvironment env)
    {
        _runner = runner;
        _env = env;
    }

    public async Task InstallAsync(IReadOnlyList<string> packages, IProgress<OperationProgress> progress, CancellationToken ct)
    {
        ThrowIfInvalidSdkPath();
        string exe;
        List<string> args;
        ProcessOptions options;

        if (_env.UsesAndroidCli)
        {
            exe = _env.AndroidCliPath;
            // The Android CLI writes package paths with '/' ("system-images/android-36/google_apis/x86_64").
            args = [.. _env.AndroidCliBaseArgs, "sdk", "install", "--no-downgrade", .. packages.Select(p => p.Replace(';', '/'))];
            options = _env.CreateOptions("android");
        }
        else
        {
            exe = _env.SdkManagerPath;
            args = [$"--sdk_root={_env.SdkRootOrDefault}", "--install", .. packages];
            options = _env.CreateOptions("sdkmanager");
            // Licenses must already be accepted (LicenseService). If one isn't, sdkmanager asks on stdin;
            // we send "n" so it skips the package instead of hanging forever.
            options.StandardInput = "n\n";
        }

        options.OnLine = line =>
        {
            if (TryParseProgress(line, out var pct, out var text))
                progress.Report(new(pct / 100.0, text.Length > 0 ? text : $"Installing… {pct}%"));
            else if (line.Length < 160)
                progress.Report(new(null, line)); // show what the tool is doing even without a percentage
        };

        var result = await _runner.RunAsync(exe, args, options, ct);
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
            throw new DroidLauncherException($"Couldn't install {string.Join(", ", packages)}. The log panel shows the tool's output.",
                $"{Path.GetFileName(exe)} exit code {result.ExitCode}");
        }
        _env.Refresh();
    }

    public async Task UninstallAsync(IReadOnlyList<string> packages, IProgress<OperationProgress> progress, CancellationToken ct)
    {
        ThrowIfInvalidSdkPath();
        progress.Report(new(null, "Uninstalling…"));
        var (exe, args, source) = _env.UsesAndroidCli
            ? (_env.AndroidCliPath, new List<string>([.. _env.AndroidCliBaseArgs, "sdk", "remove", .. packages.Select(p => p.Replace(';', '/'))]), "android")
            : (_env.SdkManagerPath, new List<string>([$"--sdk_root={_env.SdkRootOrDefault}", "--uninstall", .. packages]), "sdkmanager");

        var result = await _runner.RunAsync(exe, args, _env.CreateOptions(source), ct);
        if (!result.Success)
            throw new DroidLauncherException($"Couldn't uninstall {string.Join(", ", packages)}. The log panel shows the tool's output.",
                $"{Path.GetFileName(exe)} exit code {result.ExitCode}");
        _env.Refresh();
    }

    private void ThrowIfInvalidSdkPath()
    {
        if (SdkLocator.ValidateSdkPath(_env.SdkRootOrDefault) is { } problem)
            throw new DroidLauncherException(problem + " Fix the SDK folder on the Setup page.");
    }

    /// <summary>
    /// Parses a progress line. Classic sdkmanager: "[=======       ] 20% Downloading emulator.zip...".
    /// For other formats (Android CLI) we accept any line containing "NN%".
    /// </summary>
    internal static bool TryParseProgress(string line, out int percent, out string text)
    {
        var m = ProgressBarLine().Match(line);
        if (!m.Success) m = AnyPercent().Match(line);
        if (m.Success && int.TryParse(m.Groups[1].Value, out percent) && percent <= 100)
        {
            text = m.Groups[2].Success ? m.Groups[2].Value.Trim() : line.Trim();
            return true;
        }
        percent = 0;
        text = "";
        return false;
    }

    [GeneratedRegex(@"^\s*\[[=\s>#-]*\]\s*(\d{1,3})%\s*(.*)$")]
    private static partial Regex ProgressBarLine();

    [GeneratedRegex(@"(?<![\d.])(\d{1,3})(?:\.\d+)?\s?%")]
    private static partial Regex AnyPercent();
}
