using System.Text.RegularExpressions;

namespace DroidLauncher.Core.Apps;

/// <summary>What we can offer to do when an install fails.</summary>
public enum InstallRetry
{
    None,
    /// <summary>adb install -d: allow installing an older version over a newer one.</summary>
    AllowDowngrade,
    /// <summary>adb install -t: allow apps marked "test only" (typical for debug builds from Android Studio).</summary>
    AllowTestOnly,
    /// <summary>adb install --bypass-low-target-sdk-block: Android 14+ refuses apps built for very old Android versions.</summary>
    BypassLowTargetSdk,
    /// <summary>The installed copy is signed with another key: uninstall it first (its data is lost).</summary>
    UninstallFirst,
}

public sealed record InstallFailure(string Code, string UserMessage, InstallRetry Retry, string? PackageName, string? RetryQuestion);

/// <summary>
/// adb install prints e.g. "adb: failed to install app.apk: Failure [INSTALL_FAILED_VERSION_DOWNGRADE: …]".
/// The code in brackets comes from Android's PackageManager; this maps the common ones to plain words.
/// </summary>
public static partial class InstallErrors
{
    public static InstallFailure Parse(string output)
    {
        var m = FailureCode().Match(output);
        var code = m.Success ? m.Groups[1].Value : "UNKNOWN";
        var detail = m.Success ? m.Groups[2].Value.Trim() : "";
        var package = PackageInMessage().Match(output) is { Success: true } p ? p.Groups[1].Value : null;

        return code switch
        {
            "INSTALL_FAILED_VERSION_DOWNGRADE" => new(code,
                "A newer version of this app is already installed.", InstallRetry.AllowDowngrade, package,
                "Install the older version anyway (downgrade)? The app's data is kept, but an app may not handle going back."),
            "INSTALL_FAILED_UPDATE_INCOMPATIBLE" => new(code,
                "A copy of this app signed by someone else (a different signing key) is already installed, so Android refuses to update it.",
                InstallRetry.UninstallFirst, package,
                $"Uninstall the installed copy{(package is null ? "" : $" ({package})")} first and then install this one? All data of that app on this device is deleted."),
            "INSTALL_FAILED_TEST_ONLY" => new(code,
                "This APK is marked \"test only\" (usually a debug build from Android Studio).", InstallRetry.AllowTestOnly, package,
                "Install it anyway as a test app?"),
            "INSTALL_FAILED_DEPRECATED_SDK_VERSION" => new(code,
                "This app was built for a very old Android version, and Android 14 and newer block such apps by default.",
                InstallRetry.BypassLowTargetSdk, package, "Install it anyway?"),
            // AppInstaller replaces this with the detailed NoMatchingAbis() text once it knows the CPU types.
            "INSTALL_FAILED_NO_MATCHING_ABIS" => new(code, NoMatchingAbis([], []), InstallRetry.None, package, null),
            "INSTALL_FAILED_OLDER_SDK" => new(code,
                "This app needs a newer Android version than this virtual device has. Create a device with a newer system image.",
                InstallRetry.None, package, null),
            "INSTALL_FAILED_INSUFFICIENT_STORAGE" => new(code,
                "The virtual device's internal storage is full. Uninstall apps on it, or increase \"Internal storage\" in its settings (then cold boot).",
                InstallRetry.None, package, null),
            "INSTALL_FAILED_MISSING_SPLIT" => new(code,
                "This app is a split APK and some of its parts are missing. Drop all its .apk files together (or use its .xapk).",
                InstallRetry.None, package, null),
            "INSTALL_FAILED_INVALID_APK" or "INSTALL_PARSE_FAILED_NOT_APK" or "INSTALL_PARSE_FAILED_UNEXPECTED_EXCEPTION"
                or "INSTALL_PARSE_FAILED_NO_CERTIFICATES" or "INSTALL_PARSE_FAILED_BAD_MANIFEST" or "INSTALL_PARSE_FAILED_CORRUPT" => new(code,
                "This file isn't a valid, signed APK, or it is damaged. Download it again.", InstallRetry.None, package, null),
            "INSTALL_FAILED_DUPLICATE_PERMISSION" or "INSTALL_FAILED_DUPLICATE_PERMISSION_GROUP" => new(code,
                "Another installed app already defines a permission this app wants to define. Uninstall the other app first.",
                InstallRetry.None, package, null),
            "INSTALL_FAILED_USER_RESTRICTED" or "INSTALL_FAILED_VERIFICATION_FAILURE" => new(code,
                "Android blocked the installation (Play Protect or a device policy). Check the emulator screen for a prompt.",
                InstallRetry.None, package, null),
            _ => new(code,
                $"Android refused to install it{(detail.Length > 0 ? $": {detail}" : ".")}{(code == "UNKNOWN" ? "" : $" ({code})")}",
                InstallRetry.None, package, null),
        };
    }

    /// <summary>
    /// Explains INSTALL_FAILED_NO_MATCHING_ABIS: the app's native code is for CPU types the device can't run.
    ///
    /// Most phone apps only ship ARM code. An x86_64 emulator can still run them if its system image includes
    /// Google's ARM-to-x86 translator: that's the case for the Google APIs and Google Play images (Android 11+),
    /// but not for the Default (AOSP) images. A device with the translator lists ARM in ro.product.cpu.abilist,
    /// e.g. "x86_64,arm64-v8a"; one without lists only "x86_64".
    /// </summary>
    /// <param name="appAbis">From lib/&lt;abi&gt;/ inside the APK(s); empty if unknown.</param>
    /// <param name="deviceAbis">ro.product.cpu.abilist; empty if unknown.</param>
    public static string NoMatchingAbis(IReadOnlyList<string> appAbis, IReadOnlyList<string> deviceAbis)
    {
        static bool IsArm(string abi) => abi.StartsWith("arm", StringComparison.OrdinalIgnoreCase);
        var app = string.Join(", ", appAbis);
        var device = string.Join(", ", deviceAbis);

        if (appAbis.Count > 0 && appAbis.All(IsArm) && deviceAbis.Count > 0 && !deviceAbis.Any(IsArm))
            return $"This app only contains code for ARM phones ({app}). This virtual device can only run {device} code and has no ARM translation. " +
                   "ARM translation is only included in Google APIs and Google Play system images (Android 11 and newer), not in Default (AOSP) images. " +
                   "Install a Google APIs or Google Play image on the System images page, create a device with it, and install the app there.";

        if (appAbis.Count > 0 && deviceAbis.Count > 0)
            return $"This app contains native code for {app}, but this virtual device can only run {device}. " +
                   "Look for a version of the app built for x86_64, or use a device with a Google APIs or Google Play image (they can translate ARM code).";

        return "This app contains native code for CPU types this virtual device can't run (usually ARM-only apps on an image without ARM translation). " +
               "Google APIs and Google Play images (Android 11+) can translate ARM code; Default (AOSP) images can't.";
    }

    // Failure [INSTALL_FAILED_X: some text]   or   Failure [INSTALL_FAILED_X]
    [GeneratedRegex(@"Failure \[([A-Z_]+)(?::\s*([^\]]*))?\]")]
    private static partial Regex FailureCode();

    // "Existing package com.foo signatures do not match", "Package com.foo signatures do not match previously installed version"
    [GeneratedRegex(@"[Pp]ackage ([A-Za-z][\w]*(?:\.[\w]+)+)")]
    private static partial Regex PackageInMessage();
}
