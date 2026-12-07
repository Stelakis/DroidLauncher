using DroidLauncher.Core.Logging;
using Microsoft.Win32;

namespace DroidLauncher.Core.Settings;

public enum EmulatorThemeChoice { LeaveAsIs, FollowWindows, Light, Dark }

/// <summary>
/// The emulator draws its own window frame, toolbar and Extended Controls, and keeps its theme in its own
/// settings (Extended Controls → Settings → Theme). On Windows those settings live in the registry:
///   HKCU\Software\Android Open Source Project\Emulator\set   value "theme" (DWORD): 0 = light, 1 = dark
/// The emulator reads it when it starts, so DroidLauncher writes it just before a launch — only if you chose
/// something other than "Leave as is" on the Settings page, and only if it differs from what's there.
/// </summary>
public static class EmulatorWindowTheme
{
    internal const string KeyPath = @"Software\Android Open Source Project\Emulator\set";
    internal const string ValueName = "theme";
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static EmulatorThemeChoice Parse(string? value) =>
        Enum.TryParse<EmulatorThemeChoice>(value, ignoreCase: true, out var c) ? c : EmulatorThemeChoice.LeaveAsIs;

    /// <summary>The registry value to write, or null to leave it alone.</summary>
    internal static int? ValueFor(EmulatorThemeChoice choice, bool windowsAppsUseLight) => choice switch
    {
        EmulatorThemeChoice.Light => 0,
        EmulatorThemeChoice.Dark => 1,
        EmulatorThemeChoice.FollowWindows => windowsAppsUseLight ? 0 : 1,
        _ => null,
    };

    /// <summary>Windows Settings → Personalization → Colors → "Choose your default app mode".</summary>
    public static bool WindowsAppsUseLight()
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue("AppsUseLightTheme") is not int v || v != 0;
    }

    /// <summary>"Light", "Dark" or "not set" — what the emulator will use right now.</summary>
    public static string Current()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        return key?.GetValue(ValueName) switch { 0 => "Light", 1 => "Dark", null => "not set (light)", var v => $"unknown ({v})" };
    }

    public static void ApplyBeforeLaunch(EmulatorThemeChoice choice, AppLog log)
    {
        try
        {
            var wanted = ValueFor(choice, choice == EmulatorThemeChoice.FollowWindows && WindowsAppsUseLight());
            if (wanted is null) return;
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
            if (key.GetValue(ValueName) is int current && current == wanted) return;
            key.SetValue(ValueName, wanted.Value, RegistryValueKind.DWord);
            log.Info($"Emulator window theme set to {(wanted == 1 ? "dark" : "light")} (Settings page: {choice}).");
        }
        catch (Exception ex)
        {
            // Never block a launch because of the window colour.
            log.Warn($"Couldn't set the emulator window theme: {ex.Message}");
        }
    }
}
