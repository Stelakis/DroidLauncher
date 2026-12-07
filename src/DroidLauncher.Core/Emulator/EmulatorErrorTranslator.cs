namespace DroidLauncher.Core.Emulator;

/// <summary>
/// Turns the last lines the emulator printed before it quit into one sentence you can act on.
/// The raw output always stays in the log.
/// </summary>
public static class EmulatorErrorTranslator
{
    private static readonly (string[] AnyOf, string Message)[] Rules =
    [
        (["requires hardware acceleration", "hypervisor driver is not installed", "whpx is not", "haxm", "aehd is not", "acceleration is not"],
            "The emulator needs hardware acceleration (WHPX or AEHD), and it isn't working. Open Setup and run the acceleration check."),
        (["another emulator instance", "multiple emulators with the same avd", "running multiple emulators"],
            "This virtual device is already running in another emulator window. Close that one first."),
        (["unknown avd name", "no avd specified"],
            "The emulator could not find this virtual device. Click Refresh and try again."),
        (["not enough disk space", "no space left", "does not have enough disk space"],
            "There isn't enough free disk space to start this virtual device. Free some space on the drive that holds your AVDs."),
        (["cannot find avd system path", "kernel file", "system image", "image.sysdir"],
            "The system image of this virtual device is missing or damaged. Reinstall it on the System images page."),
        (["missing emulator engine", "emulator engine program", "could not find qemu"],
            "The Android Emulator installation is incomplete. Reinstall it from the Setup page."),
        (["not enough memory", "failed to allocate", "cannot allocate memory", "out of memory"],
            "Windows couldn't give the emulator enough memory. Close other programs or lower this device's RAM in its settings."),
        (["vulkan", "opengl", "gles", "gpu"],
            "The emulator's graphics failed to start. Try changing Graphics to \"Software (SwiftShader)\" in this device's settings."),
    ];

    public static string Translate(IReadOnlyList<string> lastLines, int? exitCode)
    {
        // Look at error lines first; plain INFO lines mention words like "gpu" all the time.
        var errors = lastLines.Where(IsErrorLine).ToList();
        var errorText = string.Join('\n', errors).ToLowerInvariant();
        foreach (var (anyOf, message) in Rules)
            if (anyOf.Any(errorText.Contains)) return message;

        // Some messages come without an ERROR tag. Skip the last (GPU) rule here: too many false hits.
        var allText = string.Join('\n', lastLines).ToLowerInvariant();
        foreach (var (anyOf, message) in Rules[..^1])
            if (anyOf.Any(allText.Contains)) return message;

        var last = errors.LastOrDefault();
        var code = exitCode is int c ? $" (exit code {c})" : "";
        return last is null
            ? $"The emulator closed before Android finished booting{code}. The log panel shows its full output."
            : $"The emulator closed before Android finished booting{code}:\n\n{Clean(last)}\n\nThe log panel shows its full output.";
    }

    internal static bool IsErrorLine(string line) =>
        line.Contains("ERROR", StringComparison.Ordinal) || line.Contains("FATAL", StringComparison.Ordinal) ||
        line.Contains("PANIC", StringComparison.Ordinal);

    /// <summary>"ERROR   | Something broke" → "Something broke".</summary>
    private static string Clean(string line)
    {
        var bar = line.IndexOf('|');
        if (bar >= 0) return line[(bar + 1)..].Trim();
        var colon = line.IndexOf("PANIC:", StringComparison.Ordinal);
        return colon >= 0 ? line[(colon + 6)..].Trim() : line.Trim();
    }
}
