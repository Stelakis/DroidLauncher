using System.Text.RegularExpressions;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Processes;

namespace DroidLauncher.Core.Sdk;

public sealed record SdkLicense(string Id, int Index, int Count, string Text);

public sealed record LicenseReviewResult(int Accepted, int Declined, bool AllAlreadyAccepted);

/// <summary>
/// Drives "sdkmanager --licenses" and shows every license to you through a callback.
/// We answer "y" only when the callback returns true, meaning you clicked Accept in the dialog.
///
/// Accepted licenses are stored by sdkmanager itself as hash files in &lt;sdk&gt;\licenses.
/// </summary>
public sealed partial class LicenseService
{
    private readonly ProcessRunner _runner;
    private readonly SdkEnvironment _env;
    private readonly AppLog _log;

    public LicenseService(ProcessRunner runner, SdkEnvironment env, AppLog log)
    {
        _runner = runner;
        _env = env;
        _log = log;
    }

    /// <summary>Quick check without running Java: has the main SDK license ever been accepted?</summary>
    public bool IsMainLicenseAccepted() =>
        _env.Sdk is { } sdk && File.Exists(Path.Combine(sdk.Root, "licenses", "android-sdk-license"));

    public async Task<LicenseReviewResult> ReviewAsync(Func<SdkLicense, Task<bool>> askUser, CancellationToken ct)
    {
        var options = _env.CreateOptions("sdkmanager");
        var args = new[] { $"--sdk_root={_env.SdkRootOrDefault}", "--licenses" };

        await using var session = _runner.StartInteractive(_env.SdkManagerPath, args, options);
        int accepted = 0, declined = 0;
        bool sawAnyPrompt = false;

        while (true)
        {
            var chunk = await session.WaitForAsync(IsPrompt, ct);
            if (chunk is null) break; // process ended: nothing more to answer

            sawAnyPrompt = true;
            if (chunk.Contains("Review licenses that have not been accepted", StringComparison.OrdinalIgnoreCase))
            {
                // Just "do you want to see them?". You already said yes by clicking the button.
                await session.SendLineAsync("y");
                continue;
            }

            var license = ParseLicense(chunk);
            if (license is null)
            {
                // A prompt we don't understand: answer "no" (the safe choice) and keep the log for diagnosis.
                _log.Warn("Unrecognised sdkmanager prompt, answering 'n':" + Environment.NewLine + chunk);
                await session.SendLineAsync("n");
                continue;
            }

            bool ok = await askUser(license);
            await session.SendLineAsync(ok ? "y" : "n");
            if (ok) accepted++; else declined++;
        }

        var exit = await session.WaitForExitAsync(ct);
        if (exit != 0 && !sawAnyPrompt)
            throw new DroidLauncherException("sdkmanager couldn't check the licenses. See the log for details.", $"sdkmanager --licenses exit code {exit}");

        return new LicenseReviewResult(accepted, declined, AllAlreadyAccepted: !sawAnyPrompt);
    }

    internal static bool IsPrompt(string text)
    {
        var t = text.TrimEnd();
        return t.EndsWith("(y/N)?", StringComparison.Ordinal) || t.EndsWith("(y/N):", StringComparison.Ordinal);
    }

    /// <summary>
    /// Parses one license block:
    ///   1/7: License android-sdk-license:
    ///   ---------------------------------------
    ///   Terms and Conditions ...
    ///   ---------------------------------------
    ///   Accept? (y/N):
    /// </summary>
    internal static SdkLicense? ParseLicense(string chunk)
    {
        var m = LicenseBlock().Match(chunk.Replace("\r", ""));
        if (!m.Success) return null;
        return new SdkLicense(
            Id: m.Groups[3].Value,
            Index: int.Parse(m.Groups[1].Value),
            Count: int.Parse(m.Groups[2].Value),
            Text: m.Groups[4].Value.Trim());
    }

    [GeneratedRegex(@"(\d+)/(\d+): License ([^\s:]+):\s*\n-{5,}\n(.*?)\n-{5,}\s*Accept\? \(y/N\):\s*$", RegexOptions.Singleline)]
    private static partial Regex LicenseBlock();
}
