using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Processes;
using DroidLauncher.Core.Settings;

namespace DroidLauncher.Core.Sdk;

/// <summary>
/// The current SDK + JDK, re-detected on demand. Every service that runs an SDK tool asks this class
/// for the tool path and for the environment variables the tool needs.
///
/// We only set JAVA_HOME / ANDROID_SDK_ROOT for the child processes we start; your system environment
/// variables are never modified.
/// </summary>
public sealed class SdkEnvironment
{
    private readonly SettingsStore _settings;

    public SdkInfo? Sdk { get; private set; }
    public JdkInfo? Jdk { get; private set; }

    public SdkEnvironment(SettingsStore settings)
    {
        _settings = settings;
        Refresh();
    }

    public void Refresh()
    {
        Sdk = SdkLocator.Locate(_settings.Settings.SdkPath);
        Jdk = JdkLocator.Locate(_settings.Settings.JdkPath);
    }

    /// <summary>Where the SDK is, or where we'd install it.</summary>
    public string SdkRootOrDefault => Sdk?.Root ?? _settings.Settings.SdkPath ?? SdkLocator.DefaultInstallPath;

    public ProcessOptions CreateOptions(string logSource)
    {
        var o = new ProcessOptions { LogSource = logSource };
        if (Sdk is not null)
        {
            o.Environment["ANDROID_SDK_ROOT"] = Sdk.Root;
            o.Environment["ANDROID_HOME"] = Sdk.Root;
        }
        if (Jdk is not null)
        {
            o.Environment["JAVA_HOME"] = Jdk.Home;
            o.Environment["PATH"] = Path.Combine(Jdk.Home, "bin") + ";" + Environment.GetEnvironmentVariable("PATH");
        }
        return o;
    }

    /// <summary>True for Command-line Tools 24+, where package management goes through android.exe.</summary>
    public bool UsesAndroidCli => Sdk?.AndroidCli is not null;

    public string AndroidCliPath => Sdk?.AndroidCli ?? throw Missing("Android CLI (Command-line Tools 24+)");

    /// <summary>
    /// Common arguments for every android.exe call:
    ///   --no-metrics  → don't send usage statistics to Google (privacy-friendly default)
    ///   --sdk=…       → which SDK folder to manage
    /// </summary>
    public IEnumerable<string> AndroidCliBaseArgs => ["--no-metrics", $"--sdk={SdkRootOrDefault}"];

    // These throw a friendly error when a tool is missing, so callers don't need null checks.
    public string SdkManagerPath => RequireJava(Sdk?.SdkManager ?? throw Missing("Android SDK Command-line Tools"));
    public string AvdManagerPath => RequireJava(Sdk?.AvdManager ?? throw Missing("Android SDK Command-line Tools"));
    public string EmulatorPath => Sdk?.Emulator ?? throw Missing("Android Emulator");
    public string AdbPath => Sdk?.Adb ?? throw Missing("Android SDK Platform-Tools (adb)");

    private string RequireJava(string tool) => Jdk is not null ? tool
        : throw new DroidLauncherException(
            $"sdkmanager and avdmanager need Java {JdkLocator.MinimumMajorVersion} or newer, and none was found. Install it from the Setup page.");

    private static DroidLauncherException Missing(string component) =>
        new($"{component} is not installed. Open the Setup page to install it.");
}
