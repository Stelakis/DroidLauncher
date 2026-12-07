using System.Text.RegularExpressions;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Processes;
using DroidLauncher.Core.Settings;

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
    public const string TermsUrl = "https://developer.android.com/studio/terms";

    private readonly ProcessRunner _runner;
    private readonly SdkEnvironment _env;
    private readonly SettingsStore _settings;
    private readonly AppLog _log;

    public LicenseService(ProcessRunner runner, SdkEnvironment env, SettingsStore settings, AppLog log)
    {
        _runner = runner;
        _env = env;
        _settings = settings;
        _log = log;
    }

    /// <summary>
    /// Command-line Tools 24+ (Android CLI) no longer ask y/N per license: by using the tools you agree to
    /// the Android SDK Terms. So DroidLauncher shows those terms and asks you once (<see cref="AcceptTerms"/>).
    /// Older tools use the classic interactive flow (<see cref="ReviewAsync"/>).
    /// </summary>
    public bool UsesTermsConsent => _env.UsesAndroidCli;

    /// <summary>Quick check without running anything: are the licenses accepted?</summary>
    public bool IsMainLicenseAccepted() => UsesTermsConsent
        ? _settings.Settings.SdkTermsAcceptedUtc is not null
        : _env.Sdk is { } sdk && File.Exists(Path.Combine(sdk.Root, "licenses", "android-sdk-license"));

    /// <summary>Records that you clicked "I agree" on the Android SDK Terms.</summary>
    public void AcceptTerms()
    {
        _settings.Settings.SdkTermsAcceptedUtc = DateTime.UtcNow;
        _settings.Save();
        _log.Info($"Android SDK Terms ({TermsUrl}) accepted by the user.");
    }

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
