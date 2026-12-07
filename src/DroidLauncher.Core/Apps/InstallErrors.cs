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
            "INSTALL_FAILED_NO_MATCHING_ABIS" => new(code,
                "This app contains native code only for other CPU types (usually ARM phones), and this system image can't run it. " +
                "Android 11 (API 30) and newer x86_64 images can translate ARM code, so try a device with a newer Android version.",
                InstallRetry.None, package, null),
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

    // Failure [INSTALL_FAILED_X: some text]   or   Failure [INSTALL_FAILED_X]
    [GeneratedRegex(@"Failure \[([A-Z_]+)(?::\s*([^\]]*))?\]")]
    private static partial Regex FailureCode();

    // "Existing package com.foo signatures do not match", "Package com.foo signatures do not match previously installed version"
    [GeneratedRegex(@"[Pp]ackage ([A-Za-z][\w]*(?:\.[\w]+)+)")]
    private static partial Regex PackageInMessage();
}
