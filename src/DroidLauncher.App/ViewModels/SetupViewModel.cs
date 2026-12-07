using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DroidLauncher.App.Services;
using DroidLauncher.Core.Accel;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Sdk;
using DroidLauncher.Core.Settings;

namespace DroidLauncher.App.ViewModels;

/// <summary>
/// Phase 0: "is this PC ready to run Android emulators?"
/// Checks Java, the SDK and its three tool packages, licenses, and hardware acceleration,
/// and offers to fix each one. Anything that installs software or changes Windows asks you first.
/// </summary>
public sealed partial class SetupViewModel : BusyViewModel
{
    private static readonly string[] RequiredPackages = ["platform-tools", "emulator"];

    private readonly SdkEnvironment _env;
    private readonly SettingsStore _settings;
    private readonly SdkBootstrapper _bootstrapper;
    private readonly SdkManagerService _sdkManager;
    private readonly LicenseService _licenses;
    private readonly JdkInstaller _jdkInstaller;
    private readonly AccelerationChecker _accel;

    public CheckItem Java { get; } = new("Java (JDK 17 or newer)");
    public CheckItem SdkFolder { get; } = new("Android SDK folder");
    public CheckItem CmdlineTools { get; } = new("Command-line Tools (sdkmanager, avdmanager)");
    public CheckItem PlatformTools { get; } = new("Platform-Tools (adb)");
    public CheckItem Emulator { get; } = new("Android Emulator");
    public CheckItem Licenses { get; } = new("SDK licenses");
    public CheckItem Firmware { get; } = new("CPU virtualization (AMD-V / SVM in BIOS)");
    public CheckItem Hypervisor { get; } = new("Emulator acceleration (WHPX / AEHD)");

    /// <summary>Step-by-step instructions when acceleration isn't working.</summary>
    public ObservableCollection<string> AccelAdvice { get; } = [];

    [ObservableProperty] private bool _isReady;

    /// <summary>Command-line Tools, Platform-Tools and the Emulator are all present (quick file check).</summary>
    public bool IsSdkInstalled => _env.Sdk?.IsComplete == true;
    [ObservableProperty] private bool _canEnableWhpx;

    public SetupViewModel(AppLog log, IDialogService dialogs, SdkEnvironment env, SettingsStore settings,
        SdkBootstrapper bootstrapper, SdkManagerService sdkManager, LicenseService licenses,
        JdkInstaller jdkInstaller, AccelerationChecker accel) : base(log, dialogs)
    {
        _env = env;
        _settings = settings;
        _bootstrapper = bootstrapper;
        _sdkManager = sdkManager;
        _licenses = licenses;
        _jdkInstaller = jdkInstaller;
        _accel = accel;
        RefreshLocalChecks();
    }

    // ───────────────────────── Checks ─────────────────────────

    /// <summary>Fast checks (only looks at files, runs nothing).</summary>
    private void RefreshLocalChecks()
    {
        _env.Refresh();

        if (_env.Jdk is { } jdk)
        {
            Java.Set(CheckState.Ok, $"Java {jdk.VersionText} ({jdk.Origin}): {jdk.Home}");
        }
        else
        {
            var old = JdkLocator.FindAll(_settings.Settings.JdkPath).FirstOrDefault();
            Java.Set(CheckState.Error, old is null
                ? "Not found. sdkmanager and avdmanager are Java programs, so a JDK is required."
                : $"Found Java {old.VersionText} at {old.Home}, but version {JdkLocator.MinimumMajorVersion}+ is required.");
        }

        if (_env.Sdk is { } sdk)
        {
            var problem = SdkLocator.ValidateSdkPath(sdk.Root);
            SdkFolder.Set(problem is null ? CheckState.Ok : CheckState.Error,
                problem is null ? $"{sdk.Root}  (found via {sdk.Origin})" : $"{problem} Click \"Install / repair SDK…\" to fix this.");
            CmdlineTools.Set(sdk.HasCmdlineTools ? CheckState.Ok : CheckState.Error,
                !sdk.HasCmdlineTools ? "Not installed"
                : sdk.AndroidCli is not null ? $"{Path.GetDirectoryName(sdk.SdkManager)}  (includes the new Android CLI)"
                : sdk.SdkManager!);
            PlatformTools.Set(sdk.HasPlatformTools ? CheckState.Ok : CheckState.Error, sdk.HasPlatformTools ? sdk.Adb! : "Not installed");
            Emulator.Set(sdk.HasEmulator ? CheckState.Ok : CheckState.Error, sdk.HasEmulator ? sdk.Emulator! : "Not installed");
        }
        else
        {
            SdkFolder.Set(CheckState.Error, $"No Android SDK found. It will be installed to {_env.SdkRootOrDefault}");
            foreach (var c in new[] { CmdlineTools, PlatformTools, Emulator }) c.Set(CheckState.Error, "Not installed");
        }

        var accepted = _licenses.IsMainLicenseAccepted();
        Licenses.Set(accepted ? CheckState.Ok : CheckState.Warning, (accepted, _licenses.UsesTermsConsent) switch
        {
            (true, true) => $"Android SDK Terms accepted on {_settings.Settings.SdkTermsAcceptedUtc!.Value.ToLocalTime():d}",
            (true, false) => "Android SDK license accepted",
            (false, true) => "Not accepted yet. The new Android CLI uses one set of Android SDK Terms instead of per-package licenses.",
            (false, false) => "Not accepted yet",
        });

        UpdateReady();
    }

    private void UpdateReady() =>
        IsReady = _env.Jdk is not null && _env.Sdk?.IsComplete == true && SdkFolder.State == CheckState.Ok
                  && Licenses.State == CheckState.Ok && Hypervisor.State == CheckState.Ok;

    [RelayCommand]
    private Task RefreshAsync() => RunBusyAsync("Checking your system…", async (ct, _) =>
    {
        RefreshLocalChecks();
        await CheckAccelerationCoreAsync(ct);
    });

    private async Task CheckAccelerationCoreAsync(CancellationToken ct)
    {
        Firmware.Set(CheckState.Working, "Checking…");
        Hypervisor.Set(CheckState.Working, "Checking…");
        var s = await _accel.CheckAsync(ct);

        Firmware.Set(
            s.VirtualizationInFirmware switch { true => CheckState.Ok, false => CheckState.Error, null => s.HypervisorPresent ? CheckState.Ok : CheckState.Unknown },
            s.VirtualizationInFirmware switch
            {
                true => "Enabled",
                false => "Disabled in BIOS/UEFI",
                null => s.HypervisorPresent ? "Windows hypervisor is running, so virtualization is enabled" : "Windows couldn't report it",
            });

        if (s.Emulator is null)
            Hypervisor.Set(CheckState.Warning, "Install the Android Emulator first; it performs this check itself.");
        else
            Hypervisor.Set(s.Emulator.Usable ? CheckState.Ok : CheckState.Error,
                string.IsNullOrWhiteSpace(s.Emulator.Message) ? $"accel-check code {s.Emulator.Code}" : s.Emulator.Message);

        AccelAdvice.Clear();
        foreach (var a in s.Advice) AccelAdvice.Add(a);
        CanEnableWhpx = s.Emulator is { Usable: false } && s.Emulator.Backend != AccelBackend.Whpx;
        UpdateReady();
    }

    // ───────────────────────── Java ─────────────────────────

    [RelayCommand]
    private Task InstallJavaAsync() => RunBusyAsync("Installing Java…", async (ct, progress) =>
    {
        if (!Dialogs.Confirm("Install Java",
                $"DroidLauncher will run:\n\n  winget install {JdkInstaller.WingetPackageId}\n\n" +
                "This installs Microsoft Build of OpenJDK 21 (free, GPLv2 + Classpath Exception license) on your PC. " +
                "Windows will ask for administrator permission.\n\nContinue?"))
            return;

        progress.Report(new(null, "Installing Microsoft OpenJDK 21 with winget… (watch for a Windows permission prompt)"));
        await _jdkInstaller.InstallAsync(ct);
        RefreshLocalChecks();
        if (_env.Jdk is null)
            throw new DroidLauncherException("winget finished, but the new JDK wasn't found. Try 'Choose JDK folder…' and select it (usually C:\\Program Files\\Microsoft\\jdk-21…).");
        Dialogs.ShowInfo($"Java {_env.Jdk.VersionText} is ready.");
    });

    [RelayCommand]
    private void ChooseJavaFolder()
    {
        var folder = Dialogs.PickFolder("Select a JDK folder (the one that contains bin\\java.exe)");
        if (folder is null) return;
        var jdk = JdkLocator.Inspect(folder, "settings");
        if (jdk is null) { Dialogs.ShowError("That folder doesn't look like a JDK (no bin\\java.exe and release file)."); return; }
        if (jdk.MajorVersion < JdkLocator.MinimumMajorVersion) { Dialogs.ShowError($"That is Java {jdk.VersionText}. Version {JdkLocator.MinimumMajorVersion} or newer is required."); return; }
        _settings.Settings.JdkPath = folder;
        _settings.Save();
        Log.Info($"JDK set to {folder}");
        RefreshLocalChecks();
    }

    // ───────────────────────── SDK ─────────────────────────

    [RelayCommand]
    private Task InstallSdkAsync() => RunBusyAsync("Installing the Android SDK…", async (ct, progress) =>
    {
        if (_env.Jdk is null)
            throw new DroidLauncherException("Java is needed first: install it (or choose a JDK folder) in the Java section above.");

        // 0. The SDK must live in its own folder (not E:\ etc.). Offer to move existing components.
        if (!FixSdkLocation())
            return;

        var root = _env.SdkRootOrDefault;
        var missing = MissingPackages();
        if (_env.Sdk?.HasCmdlineTools == true && missing.Count == 0)
        {
            Dialogs.ShowInfo("All required SDK components are already installed.");
            return;
        }

        if (!Dialogs.Confirm("Install Android SDK",
                $"The Android SDK will be installed to:\n\n  {root}\n\n" +
                "Everything is downloaded from Google (dl.google.com):\n" +
                "  • Command-line Tools (~150 MB)\n  • Platform-Tools (adb)\n  • Android Emulator (~300 MB)\n\n" +
                "You'll be asked to review the SDK licenses before anything except the Command-line Tools is installed.\n\nContinue?"))
            return;

        // 1. Command-line tools (contains sdkmanager itself)
        if (_env.Sdk?.HasCmdlineTools != true)
        {
            await _bootstrapper.InstallCmdlineToolsAsync(root, progress, ct);
            _settings.Settings.SdkPath = root;
            _settings.Save();
            RefreshLocalChecks();
        }

        // 2. Licenses / terms, with your explicit acceptance
        if (!_licenses.IsMainLicenseAccepted())
        {
            progress.Report(new(null, "Waiting for you to review the SDK license terms…"));
            await ReviewLicensesCoreAsync(ct);
            if (!_licenses.IsMainLicenseAccepted())
                throw new DroidLauncherException("The Android SDK terms weren't accepted, so Platform-Tools and the Emulator can't be installed.");
        }

        // 3. platform-tools + emulator through sdkmanager
        missing = MissingPackages();
        if (missing.Count > 0)
        {
            progress.Report(new(0, $"Installing {string.Join(", ", missing)}…"));
            await _sdkManager.InstallAsync(missing, progress, ct);
        }

        RefreshLocalChecks();
        await CheckAccelerationCoreAsync(ct);
        Dialogs.ShowInfo("The Android SDK is installed.");
    });

    private List<string> MissingPackages()
    {
        var list = new List<string>();
        if (_env.Sdk?.HasPlatformTools != true) list.Add(RequiredPackages[0]);
        if (_env.Sdk?.HasEmulator != true) list.Add(RequiredPackages[1]);
        return list;
    }

    /// <summary>
    /// If the SDK folder is unusable (drive root, non-ASCII path), propose a proper folder and move the
    /// SDK components there, after asking. Returns false if you said no.
    /// </summary>
    private bool FixSdkLocation()
    {
        var current = _env.SdkRootOrDefault;
        var problem = SdkLocator.ValidateSdkPath(current);
        if (problem is null) return true;

        var suggestion = SdkLocator.SuggestSdkPath(current);
        if (SdkLocator.ValidateSdkPath(suggestion) is not null) suggestion = SdkLocator.DefaultInstallPath;
        var movable = Directory.Exists(current) ? SdkRelocator.FindMovable(current, suggestion) : [];

        var message = $"{problem}\n\nUse this folder instead?\n\n  {suggestion}\n";
        if (movable.Count > 0)
            message += $"\nThese SDK folders will be moved there (nothing else is touched):\n" +
                       string.Join("\n", movable.Select(m => $"  • {Path.Combine(current, m)}")) + "\n";
        if (!Dialogs.Confirm("SDK folder", message))
            return false;

        if (movable.Count > 0) SdkRelocator.Move(current, suggestion, movable, Log);
        else Directory.CreateDirectory(suggestion);

        _settings.Settings.SdkPath = suggestion;
        _settings.Save();
        Log.Info($"SDK folder set to {suggestion}");
        RefreshLocalChecks();
        return true;
    }

    [RelayCommand]
    private void ChooseSdkFolder()
    {
        var folder = Dialogs.PickFolder("Select an existing Android SDK folder, or an empty folder to install into", _env.SdkRootOrDefault);
        if (folder is null) return;
        if (SdkLocator.ValidateSdkPath(folder) is { } problem)
        {
            Dialogs.ShowError(problem);
            return;
        }
        _settings.Settings.SdkPath = folder;
        _settings.Save();
        Log.Info($"SDK folder set to {folder}");
        RefreshLocalChecks();
    }

    [RelayCommand]
    private void OpenSdkFolder()
    {
        if (_env.Sdk is { } sdk) Process.Start(new ProcessStartInfo { FileName = sdk.Root, UseShellExecute = true });
    }

    // ───────────────────────── Licenses ─────────────────────────

    [RelayCommand]
    private Task ReviewLicensesAsync() => RunBusyAsync("Reviewing SDK licenses…", async (ct, _) =>
    {
        var result = await ReviewLicensesCoreAsync(ct);
        if (result.AllAlreadyAccepted) Dialogs.ShowInfo("All SDK licenses are already accepted.");
    });

    private async Task<LicenseReviewResult> ReviewLicensesCoreAsync(CancellationToken ct)
    {
        if (_licenses.UsesTermsConsent)
        {
            // New Android CLI: one set of terms, asked by DroidLauncher itself.
            var agreed = Dialogs.ShowSdkTerms();
            if (agreed) _licenses.AcceptTerms();
            else Log.Warn("Android SDK Terms declined.");
            RefreshLocalChecks();
            return new LicenseReviewResult(agreed ? 1 : 0, agreed ? 0 : 1, AllAlreadyAccepted: false);
        }

        // The callback runs once per license; the dialog blocks until you click Accept or Decline.
        var result = await _licenses.ReviewAsync(license => Task.FromResult(Dialogs.ShowLicense(license)), ct);
        Log.Info($"Licenses: {result.Accepted} accepted, {result.Declined} declined.");
        RefreshLocalChecks();
        return result;
    }

    // ───────────────────────── Acceleration ─────────────────────────

    [RelayCommand]
    private Task CheckAccelerationAsync() => RunBusyAsync("Checking hardware acceleration…", (ct, _) => CheckAccelerationCoreAsync(ct));

    [RelayCommand]
    private Task EnableWhpxAsync() => RunBusyAsync("Enabling Windows Hypervisor Platform…", async (ct, _) =>
    {
        if (!Dialogs.Confirm("Change Windows settings",
                "This turns on the Windows feature \"Windows Hypervisor Platform\", with this command run as administrator:\n\n" +
                "  Enable-WindowsOptionalFeature -Online -FeatureName HypervisorPlatform -All\n\n" +
                "Windows will show a permission prompt, and you'll need to RESTART the PC afterwards.\n\n" +
                "Note: if you use the AEHD driver, it can't run at the same time as WHPX.\n\nContinue?"))
            return;

        if (await _accel.EnableWhpxElevatedAsync(ct))
            Dialogs.ShowInfo("Windows Hypervisor Platform was enabled. Restart your PC, then press \"Re-check\".");
        else
            Dialogs.ShowError("The feature could not be enabled (or the permission prompt was declined). " +
                              "You can do it manually: Start → \"Turn Windows features on or off\" → Windows Hypervisor Platform.");
    });

    [RelayCommand]
    private void OpenWindowsFeatures() =>
        Process.Start(new ProcessStartInfo { FileName = "optionalfeatures.exe", UseShellExecute = true });

    /// <summary>Called once when the window opens.</summary>
    public Task InitializeAsync() => RefreshAsync();
}
